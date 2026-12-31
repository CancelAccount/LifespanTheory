using System;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// mod 的持久化设置，由游戏写入 ModSettings 文件。
    /// 字段新增时必须在 ExposeData 中登记，否则不会随存档/配置保存。
    /// </summary>
    public class LTSettings : ModSettings
    {
        /// <summary>是否启用生命阶段折算；关闭时完全回落原版绝对年龄计算。</summary>
        public bool enabled = true;

        /// <summary>是否放行未成年恋爱（关闭原版 16 岁未成年保护门）；默认关闭，开启时触发警告彩蛋。</summary>
        public bool allowMinorRomance = false;

        /// <summary>Humanlike 跨种族求偶的额外系数（0.05–1）；默认 100%，仅作用于不同 def 的类人种族。</summary>
        public float crossSpeciesFactor = LTConstants.DefaultCrossSpeciesFactor;

        /// <summary>
        /// 寿命差婚礼触发阈值：夫妻双方有效寿命的绝对差（年）达到该值时，
        /// 新婚双方追加「超越宿命的婚礼」心情；默认 100 年。
        /// </summary>
        public float weddingLifespanGapThreshold = LTConstants.DefaultWeddingLifespanGapThreshold;

        /// <summary>是否输出详细调试日志；仅 Debug 包设置页显示并生效，Release 包编译期移除全部调试日志调用。</summary>
        public bool verboseLogging;

        /// <summary>
        /// 寿命论倍率（D28）：达到种族成年锚的殖民者 / 囚犯 / 奴隶的成年衰老倍率；
        /// 1 倍不介入（保留原版难度设置），范围 1–6、步进 0.5，默认 1 倍。
        /// </summary>
        public float trueLifespanMultiplier = LTConstants.DefaultTrueLifespanMultiplier;

        /// <summary>
        /// 是否启用善终机制（D47）：独立开关，不跟随折算总开关；
        /// 关闭后不再掷骰、已挂起的判定也不触发。
        /// </summary>
        public bool naturalDeathEnabled = true;

        /// <summary>
        /// 上次触发闪电风暴彩蛋的 UTC 时间刻度（<see cref="DateTime.Ticks"/>）；
        /// 0 表示从未触发。用于真实时间冷却，跨暂停、存档、重启均有效。
        /// </summary>
        public long lastStormUtcTicks;

        /// <summary>序列化设置字段。</summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref enabled, "enabled", true);
            Scribe_Values.Look(ref allowMinorRomance, "allowMinorRomance", false);
            Scribe_Values.Look(ref crossSpeciesFactor, "crossSpeciesFactor", LTConstants.DefaultCrossSpeciesFactor);
            Scribe_Values.Look(ref weddingLifespanGapThreshold, "weddingLifespanGapThreshold", LTConstants.DefaultWeddingLifespanGapThreshold);
            Scribe_Values.Look(ref verboseLogging, "verboseLogging", false);
            Scribe_Values.Look(ref trueLifespanMultiplier, "trueLifespanMultiplier", LTConstants.DefaultTrueLifespanMultiplier);
            Scribe_Values.Look(ref naturalDeathEnabled, "naturalDeathEnabled", true);
            Scribe_Values.Look(ref lastStormUtcTicks, "lastStormUtcTicks", 0L);
        }
    }
}
