<#
.SYNOPSIS
    RimWorld mod 通用打包脚本：一次运行同时产出 Release 包与 Debug 包。
    复制为 <ModRoot>/Tools/Build-Release.ps1 后，只需修改下方「可配置项」。

.DESCRIPTION
    版本号唯一来源为 About/About.xml 的 <modVersion>，脚本负责：
      1. 校验工作区状态与 tag 是否已存在（仅告警，不阻塞）；
      2. 分别以 Release / Debug 配置编译（输出目录须由 csproj 隔离：
         Release -> <版本>/Assemblies，Debug -> <版本>/AssembliesDebug）；
      3. 按发布目录白名单组装两个包，复制根级必需文件（如 LoadFolders.xml），
         开发目录（Source / AssembliesDebug 等）在复制阶段即排除，并剔除指定文件模式（如 .dds）；
      4. Debug 包把包内 <modVersion> 改写为 "<版本>-debug"，仓库原文件不动；
      5. 压缩为 dist/ 下的两个 zip（UTF-8 条目名，兼容中文文件名）。
    前置要求（在 csproj 中配置）：
      - Debug/Release 输出目录隔离（AssembliesDebug / Assemblies）
      - <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>

.PARAMETER CreateRelease
    打包完成后调用 gh CLI 创建 GitHub Release 并上传两个 zip（需先 push 并已登录 gh）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Tools\Build-Release.ps1
    powershell -ExecutionPolicy Bypass -File Tools\Build-Release.ps1 -CreateRelease

.NOTES
    本文件必须保存为 UTF-8 with BOM：Windows PowerShell 5.1 会把无 BOM 的 UTF-8 脚本按系统
    ANSI（中文系统为 GBK）解码，中文字符串乱码后连引号一起被吞掉，脚本直接报语法错误。
#>
[CmdletBinding()]
param(
    [switch]$CreateRelease
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ==== 可配置项（按目标 mod 修改）====
$PackageName    = 'RomanceAgePatch'                     # 发布包顶层文件夹名（zip 解压后的目录名，通常等于 mod 文件夹名）
$AssemblyName   = 'RomanceAgePatch'                     # 编译产物 dll 名（取自 csproj 项目名，不含 .dll）
# 游戏版本目录（多版本 mod 逐个列出，脚本会逐版本编译并把各自的 dll 放进各自版本的 Assemblies）。
# 每个版本目录都必须有「<版本>\Source\<AssemblyName>.csproj」，且该 csproj 已把
# Release 输出到 <版本>\Assemblies、Debug 输出到 <版本>\AssembliesDebug。
# 例：@('1.6', '1.7')；只支持单版本时写 @('1.6')。
$GameVersionDirs = @('1.7')

# 工坊上传提示用：列出「读不了 1.7 Assets.zip」的旧版本目录（1.6 及更早）。
# 与 $GameVersionDirs 混合时提示不得勾 Don't upload source textures；只含旧版本时提示两项都不勾；
# 只支持 1.7 及以后时置为 @()，脚本会提示按 1.7-only 口径勾选。
$LegacyVersionDirs = @()
$RequiredDirs   = @('About')                            # 发布包必需目录（缺失即报错）
$IncludeDirs    = @('About', 'Languages', '1.7')       # 进入发布包的目录白名单
$OptionalDirs   = @('Languages', '1.7')  # 缺失时跳过而非报错

# 根级必需文件：版本子目录布局（LoadFolders.xml 声明「根 + 1.6」）必须带上，否则包内容缺失
$IncludeRootFiles = @('LoadFolders.xml')

# 绝不能进发布包的开发目录（相对包根）：复制阶段即用 robocopy /XD 排除，组装后兜底剔除并自检。
# 例：@('1.6\Source', '1.6\AssembliesDebug')
# 之所以必须在复制期排除：<版本>\Source\obj 下是 MSBuild 中间产物，IDE 的 C# 语言服务
# （OmniSharp）会加载工作区里新出现的 csproj 并读其中的 GeneratedMSBuildEditorConfig，
# 先整目录复制再 Remove-Item 会与它争抢句柄，偶发「正由另一进程使用」而中断打包。
$ExcludeRelativeDirs = @('1.7\Source', '1.7\AssembliesDebug')

# 需要从包内剔除的文件模式（相对包根递归匹配）：如本机后处理产物 .dds（不入库），
# 剔除后包内容才严格等于 commit 内容，避免「同 commit 在不同机器重建得到不同内容的包」
$ExcludeFilePatterns = @()

$DistDirName    = 'dist'                                # 打包输出目录（应加入 .gitignore）
$DebugModSuffix = 'debug'                               # 调试包版本号与文件名后缀
# ====================================

$RepoRoot   = Split-Path -Parent $PSScriptRoot
$AboutPath  = Join-Path $RepoRoot 'About\About.xml'
$DistDir    = Join-Path $RepoRoot $DistDirName
$StageDir   = Join-Path $DistDir 'stage'

<#
.SYNOPSIS 输出阶段提示。
#>
function Write-Step {
    param([string]$Text)
    Write-Host "==> $Text" -ForegroundColor Cyan
}

<#
.SYNOPSIS 从 About.xml 读取 <modVersion>（版本号唯一人工编辑点）。
#>
function Get-ModVersion {
    param([string]$Path)

    if (-not (Test-Path $Path)) { throw "未找到 About.xml：$Path" }

    [xml]$xml = Get-Content -Path $Path -Raw
    $version = $xml.ModMetaData.modVersion
    if ([string]::IsNullOrWhiteSpace($version)) {
        throw "About.xml 中缺少 <modVersion>，请先补全后再打包"
    }
    return $version.Trim()
}

<#
.SYNOPSIS 以指定配置编译工程，失败即终止整个流程。
#>
function Invoke-Build {
    param(
        [string]$VersionDir,
        [string]$Configuration
    )

    $csproj = Join-Path $RepoRoot "$VersionDir\Source\$AssemblyName.csproj"
    if (-not (Test-Path $csproj)) { throw ('未找到工程文件：' + $csproj + '（请检查 $GameVersionDirs 与「<版本>\Source\<工程>.csproj」布局）') }

    Write-Step "编译 $VersionDir / $Configuration 配置"
    & dotnet build $csproj -c $Configuration -v minimal
    if ($LASTEXITCODE -ne 0) { throw "$VersionDir / $Configuration 编译失败（exit $LASTEXITCODE）" }
}

<#
.SYNOPSIS 按排除清单递归复制一个白名单目录进发布包。
.DESCRIPTION
    不用「Copy-Item 整目录复制 + 事后 Remove-Item」的两段式：`<版本>\Source\obj` 下的
    中间产物会被 MSBuild 与 IDE 的 C# 语言服务（OmniSharp）读写，复制后立刻删除会与
    这些进程争抢文件句柄，偶发「正由另一进程使用」。改由 robocopy 在复制阶段就用 /XD
    排除，从根上不产生待删文件。
    ExcludeRelDirs 以包根为基准（如 `1.6\Source`），本函数只取落在本次复制目录内的部分
    （`Source`）作为排除项；若排除项等于本次目录本身，则整个目录不复制。
#>
function Copy-DirectoryExcluding {
    param(
        [string]   $SourcePath,
        [string]   $DestPath,
        [string]   $RelRoot,
        [string[]] $ExcludeRelDirs
    )

    # 把「相对包根」的排除项折算成 robocopy /XD 可用的相对路径
    $xd = @()
    foreach ($rel in $ExcludeRelDirs) {
        $normRel  = $rel     -replace '/', '\'
        $normRoot = $RelRoot -replace '/', '\'
        if ($normRel -ieq $normRoot) { return }
        $prefix = "$normRoot\"
        if ($normRel.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $xd += $normRel.Substring($prefix.Length)
        }
    }

    New-Item -ItemType Directory -Path $DestPath -Force | Out-Null

    # /R /W 显式调小：目标 dll 可能被运行中的游戏占用，robocopy 默认重试次数会长时间卡住脚本
    $robocopyArgs = @($SourcePath, $DestPath, '/E', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/R:2', '/W:1')
    if ($xd.Count -gt 0) { $robocopyArgs += '/XD'; $robocopyArgs += $xd }

    $null = & robocopy @robocopyArgs
    # robocopy 退出码 0-7 为成功（含「跳过若干文件」），>=8 才是真失败
    if ($LASTEXITCODE -ge 8) {
        throw "复制目录失败（robocopy exit $LASTEXITCODE）：$SourcePath -> $DestPath"
    }
}

<#
.SYNOPSIS 按白名单组装单个发布包目录；Debug 包改写包内版本号。
#>
function Copy-PackageLayout {
    param(
        [string]$ModRoot,
        [hashtable]$DllPaths,     # 版本目录 -> 该版本编译产物绝对路径
        [bool]$IsDebug,
        [string]$Version
    )

    if (-not $DllPaths -or $DllPaths.Count -eq 0) { throw 'DllPaths 为空：至少需要一个版本的编译产物' }
    foreach ($ver in $DllPaths.Keys) {
        $dll = $DllPaths[$ver]
        if (-not (Test-Path $dll)) {
            throw "未找到编译产物：$dll（请确认 $ver\Source 的 csproj 已按配置隔离输出目录）"
        }
    }

    if (Test-Path $ModRoot) { Remove-Item $ModRoot -Recurse -Force }
    New-Item -ItemType Directory -Path $ModRoot -Force | Out-Null

    # 白名单目录复制：必需目录缺失报错，可选目录缺失跳过
    foreach ($dir in $IncludeDirs) {
        $src = Join-Path $RepoRoot $dir
        if (-not (Test-Path $src)) {
            if ($RequiredDirs -contains $dir -or $OptionalDirs -notcontains $dir) {
                throw "发布包必需目录缺失：$dir（如该 mod 确无此目录，请从 IncludeDirs/RequiredDirs 中移除）"
            }
            Write-Warning "目录不存在，已跳过：$dir"
            continue
        }
        Copy-DirectoryExcluding -SourcePath $src -DestPath (Join-Path $ModRoot $dir) `
            -RelRoot $dir -ExcludeRelDirs $ExcludeRelativeDirs
    }

    # 根级必需文件（如 LoadFolders.xml）
    foreach ($file in $IncludeRootFiles) {
        $src = Join-Path $RepoRoot $file
        if (-not (Test-Path $src)) { throw "发布包必需文件缺失：$file" }
        Copy-Item -Path $src -Destination (Join-Path $ModRoot $file) -Force
    }

    # 兜底剔除开发目录（复制阶段已排除，正常不会命中；命中即说明排除配置失效）
    foreach ($rel in $ExcludeRelativeDirs) {
        $victim = Join-Path $ModRoot $rel
        if (Test-Path $victim) {
            Remove-Item $victim -Recurse -Force
            Write-Host "    已剔除开发目录：$rel" -ForegroundColor DarkGray
        }
    }

    # 剔除指定文件模式（如本机后处理产物 .dds），保证包内容严格等于 commit 内容
    foreach ($pattern in $ExcludeFilePatterns) {
        $victims = @(Get-ChildItem -Path $ModRoot -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue)
        if ($victims.Count -gt 0) {
            $victims | Remove-Item -Force
            Write-Host "    已剔除文件（$pattern）：$($victims.Count) 个" -ForegroundColor DarkGray
            # 自检：剔除后不应再有匹配文件残留
            $residual = @(Get-ChildItem -Path $ModRoot -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue)
            if ($residual.Count -gt 0) {
                throw "组装结果异常：包内仍存在 $pattern（残留 $($residual.Count) 个）"
            }
        }
    }

    # 编译产物逐版本放入各自版本目录下的 Assemblies（多版本 mod 每个版本一份 dll）
    foreach ($ver in $DllPaths.Keys) {
        $asmDir = Join-Path $ModRoot "$ver\Assemblies"
        New-Item -ItemType Directory -Path $asmDir -Force | Out-Null
        Copy-Item -Path $DllPaths[$ver] -Destination $asmDir -Force
    }

    # 调试包：改写包内版本号，便于玩家在游戏内 mod 列表区分（不改动仓库原文件）
    if ($IsDebug) {
        $targetAbout = Join-Path $ModRoot 'About\About.xml'
        $text = [System.IO.File]::ReadAllText($targetAbout)
        $text = [regex]::Replace($text, '<modVersion>.*?</modVersion>', "<modVersion>$Version-$DebugModSuffix</modVersion>")
        [System.IO.File]::WriteAllText($targetAbout, $text, (New-Object System.Text.UTF8Encoding $true))
    }
}

<#
.SYNOPSIS 将目录压缩为 zip（保留顶层文件夹，显式 UTF-8 条目名以兼容中文文件名）。
#>
function New-ZipFromDirectory {
    param([string]$SourceDir, [string]$DestZip)

    Add-Type -AssemblyName System.IO.Compression | Out-Null

    if (Test-Path $DestZip) { Remove-Item $DestZip -Force }
    New-Item -ItemType Directory -Path (Split-Path -Parent $DestZip) -Force | Out-Null

    $baseDir = Split-Path -Parent $SourceDir
    $fileStream = [System.IO.File]::Open($DestZip, [System.IO.FileMode]::Create)
    $archive = New-Object -TypeName System.IO.Compression.ZipArchive -ArgumentList $fileStream, ([System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -Path $SourceDir -Recurse -File) {
            $entryName = $file.FullName.Substring($baseDir.Length + 1).Replace('\', '/')
            $entry = $archive.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
            $entryStream = $entry.Open()
            try {
                $inStream = [System.IO.File]::OpenRead($file.FullName)
                try { $inStream.CopyTo($entryStream) } finally { $inStream.Dispose() }
            } finally {
                $entryStream.Dispose()
            }
        }
    } finally {
        $archive.Dispose()
        $fileStream.Dispose()
    }
}

# ================== 主流程 ==================

$version = Get-ModVersion -Path $AboutPath
Write-Step "版本号：$version"

# 工作区未提交改动会导致包内容不对应任何 commit，仅告警
$dirty = & git -C $RepoRoot status --porcelain
if ($dirty) {
    Write-Warning "工作区存在未提交改动，Debug/Release 包可能不对应任何 commit：`n$dirty"
}

# 同名 tag 已存在通常意味着忘记提升版本号
$existingTag = & git -C $RepoRoot tag -l "v$version"
if ($existingTag) {
    Write-Warning "tag v$version 已存在，请确认是否已提升 <modVersion>"
}

foreach ($ver in $GameVersionDirs) {
    Invoke-Build -VersionDir $ver -Configuration 'Release'
    Invoke-Build -VersionDir $ver -Configuration 'Debug'
}

if (Test-Path $StageDir) { Remove-Item $StageDir -Recurse -Force }
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

$releaseDlls = @{}
$debugDlls   = @{}
foreach ($ver in $GameVersionDirs) {
    $releaseDlls[$ver] = Join-Path $RepoRoot "$ver\Assemblies\$AssemblyName.dll"
    $debugDlls[$ver]   = Join-Path $RepoRoot "$ver\AssembliesDebug\$AssemblyName.dll"
}

$releaseModRoot = Join-Path $StageDir "release\$PackageName"
$debugModRoot   = Join-Path $StageDir "$DebugModSuffix\$PackageName"

Copy-PackageLayout -ModRoot $releaseModRoot `
    -DllPaths $releaseDlls `
    -IsDebug $false -Version $version

Copy-PackageLayout -ModRoot $debugModRoot `
    -DllPaths $debugDlls `
    -IsDebug $true -Version $version

$releaseZip = Join-Path $DistDir "$PackageName-$version.zip"
$debugZip   = Join-Path $DistDir "$PackageName-$version-$DebugModSuffix.zip"

New-ZipFromDirectory -SourceDir $releaseModRoot -DestZip $releaseZip
New-ZipFromDirectory -SourceDir $debugModRoot -DestZip $debugZip

Write-Step "打包完成"
Write-Host "  Release 包：$releaseZip"
Write-Host "  Debug   包：$debugZip"
Write-Host "  组装目录  ：$StageDir"

# 1.7 工坊上传口径提示：bake 只能由游戏内执行，脚本只负责说明该勾哪两项
$legacyHits = @($GameVersionDirs | Where-Object { $LegacyVersionDirs -contains $_ })
$modernHits = @($GameVersionDirs | Where-Object { $LegacyVersionDirs -notcontains $_ })
if ($legacyHits.Count -gt 0 -and $modernHits.Count -gt 0) {
    Write-Host "  工坊勾选  ：本 mod 含 $($legacyHits -join '/')，上传时【不要】勾 Don't upload source textures" -ForegroundColor Yellow
} elseif ($legacyHits.Count -gt 0) {
    Write-Host "  工坊勾选  ：本 mod 只支持 $($legacyHits -join '/')，两项都【不要】勾（Assets.zip 只有 1.7 能读）" -ForegroundColor Yellow
} else {
    Write-Host "  工坊勾选  ：可按 1.7-only 处理，勾 Build asset pack + Don't upload source textures" -ForegroundColor Yellow
}
Write-Host "  （bake 出的 Assets.zip 落在开发目录，已由 .gitignore 忽略，勿手工放进 dist/）" -ForegroundColor DarkGray

if ($CreateRelease) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        Write-Warning "未检测到 gh CLI，跳过自动发布。请手动在 GitHub 创建 Release 并上传上述两个 zip。"
    } else {
        Write-Step "创建 GitHub Release v$version（请确认代码已 push，否则 tag 会指向远程旧 commit）"
        & gh release create "v$version" $releaseZip $debugZip --title "v$version" --generate-notes
        if ($LASTEXITCODE -ne 0) { throw "gh release create 失败（exit $LASTEXITCODE）" }
    }
}
