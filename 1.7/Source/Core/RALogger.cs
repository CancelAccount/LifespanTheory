using Verse;

namespace RomanceAgePatch
{
    /// <summary>
    /// 统一日志输出（mod 级单份，供全部模块复用）。
    /// 格式为「着色 mod 前缀 + 模块前缀 + 消息」：<c>[印象色][模块] 正文</c>。
    /// 前缀与需要强调的一次性文案使用本包印象色 <see cref="ThemeColor"/>；
    /// 正文默认不染色，保留日志级别自带配色。
    /// mod 前缀优先取翻译 key，语言系统未就绪时回退硬编码常量。
    /// </summary>
    public static class RALogger
    {
        /// <summary>翻译 key：日志前缀（见 Languages/*/Keyed/RA_Keys.xml）。</summary>
        private const string PrefixKey = "RA.LogPrefix";

        /// <summary>语言系统未就绪时的兜底前缀。</summary>
        private const string FallbackPrefix = "[RomanceAgePatch]";

        /// <summary>本 mod 印象色：前缀与强调正文共用。</summary>
        public const string ThemeColor = "#fff338";

        /// <summary>当前日志前缀：翻译成功用译文，失败或语言未就绪时用兜底常量。</summary>
        private static string Prefix
        {
            get
            {
                string translated = SafeTranslate(PrefixKey);
                return (translated != PrefixKey && !string.IsNullOrEmpty(translated))
                    ? translated
                    : FallbackPrefix;
            }
        }

        /// <summary>安全翻译：语言系统未就绪或抛异常时返回 key 本身。</summary>
        private static string SafeTranslate(string key)
        {
            try
            {
                if (LanguageDatabase.activeLanguage != null)
                    return key.Translate();
            }
            catch
            {
                // 语言系统异常时静默降级到兜底前缀
            }
            return key;
        }

        /// <summary>拼接「着色 mod 前缀 + 模块前缀」。</summary>
        private static string Tag(string module)
        {
            return "<color=" + ThemeColor + ">" + Prefix + "[" + module + "]</color>";
        }

        /// <summary>用印象色强调正文（游戏内日志窗口支持富文本）。</summary>
        public static string Emphasize(string text)
        {
            return "<color=" + ThemeColor + ">" + text + "</color>";
        }

        /// <summary>普通消息：初始化、状态变更等关键信息，始终输出。</summary>
        public static void Msg(string module, string message) => Log.Message(Tag(module) + " " + message);

        /// <summary>警告：可恢复的异常状况，始终输出。</summary>
        public static void Warn(string module, string message) => Log.Warning(Tag(module) + " " + message);

        /// <summary>错误：功能不可用等需要玩家注意的问题。</summary>
        public static void Error(string module, string message) => Log.Error(Tag(module) + " " + message);

        /// <summary>仅在设置中开启详细日志时输出；设置未初始化时静默。</summary>
        public static void Debug(string module, string message)
        {
            if (RAMod.Settings != null && RAMod.Settings.verboseLogging)
                Log.Message(Tag(module) + " [调试] " + message);
        }
    }
}
