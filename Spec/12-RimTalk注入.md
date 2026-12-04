# 12. RimTalk 上下文注入

> [← 返回总览](00-总览.md)
> **来源**：Cancelation / 2026-12-03 / 「等效年龄可以作为上下文注入 RimTalk，以免 AI 对物种做出错误的年龄判断」
> **口径**：设计定稿 · 待实施（D34）
> **范围**：向 RimTalk 的 Pawn.Age 上下文追加等效年龄；RimTalk 未安装时静默跳过
> **关联**：01 提供等效年龄与有效寿命；03/04 的年龄叙事依赖同一口径

## 12.1 诉求与现象

| 场景 | 现状 | 期望 |
|---|---|---|
| 168 岁的米莉拉（寿命 750，80 岁成年） | RimTalk 只看到 `Age: 168`，容易当成老人 | 同时看到「等效年龄 26 岁」 |
| 70 岁的鼠族（寿命 70） | 只看到 `Age: 70` | 看到「已接近寿终」 |
| 未安装 RimTalk | 无影响 | 代码静默跳过 |

## 12.2 RimTalk API

反编译 `RimTalk.dll` 得到：

```csharp
ContextHookRegistry.InjectPawnSection(
    string sectionName, string modId,
    ContextCategory anchor, InjectPosition position,
    Func<Pawn, string> provider, int priority = 100);

ContextCategories.Pawn.Age;          // ContextCategory("age")
InjectPosition.After;
```

另有 `RegisterPawnVariable`（注册 `pawn.<name>` 模板变量）与 `RegisterPawnHook`（按类别追加/覆盖）。选择 `InjectPawnSection`，因为它不需要玩家修改 prompt 模板。

## 12.3 注入方案

- 软依赖：不引用 `RimTalk.dll`，用 `GenTypes.GetTypeInAnyAssembly` 反射查找类型与方法。
- 时机：`LongEventHandler.ExecuteWhenFinished`，确保所有 mod 程序集已加载。
- 锚点：`ContextCategories.Pawn.Age`，`InjectPosition.After`。
- 文本：`等效年龄 {0} 岁（实际 {1} 岁 / 有效寿命 {2} 年）`，随游戏语言翻译。
- 条件：仅 `LTAgeScaleUtility.IsSupported` 的 pawn；机械、米莉安、非有机返回空串。
- 失败：类型或方法缺失、注入异常时记 Debug/Warn 日志，不影响游戏。

## 12.4 影响面与副作用

| 维度 | 影响 | 处置 |
|---|---|---|
| RimTalk | 年龄上下文多一行 | 只在已安装时生效 |
| 性能 | 每个 pawn 上下文构建时一次折算 | 复用现有 `EquivalentAge`，开销可忽略 |
| 兼容 | 不硬引用 1.6 的 RimTalk.dll | 反射调用，缺失即跳过 |
| 语言 | 跟随游戏语言 | 中英 Keyed 同步 |

## 12.5 决策表

| # | 决策点 | 结论 | 状态 |
|---|---|---|---|
| D34 | RimTalk 等效年龄注入 | 反射调用 `InjectPawnSection`，锚点 `Pawn.Age` 之后，注入等效年龄文本；RimTalk 缺失时跳过 | 待实施 |

## 12.6 实施清单 / 实施记录

| 里程碑 | 内容 | 验收点 | 状态 |
|---|---|---|---|
| M25 | `LTRimTalkBridge` 反射桥接 + 语言文本 | 装 RimTalk 时年龄行后出现等效年龄；不装时无报错；机械/米莉安不注入 | 待实施 |

## 12.7 变更日志

| 日期 | 变更 | 依据 | 波及节 |
|---|---|---|---|
| 2026-12-03 | 新增 D34 / M25：RimTalk 等效年龄上下文注入 | 用户需求；RimTalk.dll 反编译 API | §12.1 §12.2 §12.3 §12.5 |

## 12.8 证据表

| 环节 | 依据 |
|---|---|
| 注入接口 | `RimTalk.API.ContextHookRegistry.InjectPawnSection`（反编译） |
| 锚点 | `RimTalk.API.ContextCategories.Pawn.Age`（`"age"`） |
| 插入位置 | `InjectPosition.After` |
| 等效年龄 | `LTAgeScaleUtility.EquivalentAge` / `EffectiveLifespan`（01） |
| RimTalk 版本 | 本机 `3551203752`，`1.6\Assemblies\RimTalk.dll` |
