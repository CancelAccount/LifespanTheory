using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 「放行未成年恋爱」设置的彩蛋惩罚：在玩家地图降下一场闪电风暴并投递警告信。
    /// </summary>
    public static class RAPunishment
    {
        /// <summary>原版闪电风暴事件 Def 名；仅用于读取其持续时间范围，保持与原版数值同步。</summary>
        private const string FlashstormIncidentDefName = "Flashstorm";

        /// <summary>降雨重启阈值，与原版 IncidentWorker_Flashstorm 保持一致。</summary>
        private const float RainRestartThreshold = 0.1f;

        /// <summary>
        /// 在玩家地图上生成一次闪电风暴，并投递警告信。
        /// 若当前没有玩家地图（例如在主菜单打开设置），仅记录日志并跳过。
        /// </summary>
        public static void TriggerMinorRomanceStorm()
        {
            if (IsStormOnCooldown())
            {
                RALogger.Debug(RALogModule.Options, "闪电风暴彩蛋仍在冷却中，跳过本次触发。");
                return;
            }

            Map map = ResolvePlayerMap();
            if (map == null)
            {
                RALogger.Warn(RALogModule.Options, "没有可用的玩家地图，闪电风暴未生成。");
                return;
            }

            // 仅在实际生成风暴时记录冷却起点并投递警告信；风暴进行中反复开关不再重复刷信。
            if (!SpawnFlashstorm(map))
                return;

            RAMod.Settings.lastStormUtcTicks = DateTime.UtcNow.Ticks;

            if (Find.LetterStack != null)
            {
                Find.LetterStack.ReceiveLetter(
                    "RA.Letter.LoliconPunishment.Label".Translate(),
                    "RA.Letter.LoliconPunishment.Text".Translate(),
                    LetterDefOf.NegativeEvent,
                    new LookTargets(map.Center, map));
            }

            RALogger.Msg(RALogModule.Options, "玩家开启了未成年恋爱选项，已在其地图降下闪电风暴。");
        }

        /// <summary>
        /// 判断闪电风暴彩蛋是否仍处于真实时间冷却窗口内。
        /// 以 UTC 时间刻度比较，不受游戏暂停、存档读档影响；时钟回拨（差值为负）视为冷却已结束，避免永久锁死。
        /// </summary>
        private static bool IsStormOnCooldown()
        {
            long elapsed = DateTime.UtcNow.Ticks - RAMod.Settings.lastStormUtcTicks;
            long cooldownTicks = TimeSpan.TicksPerMinute * RAConstants.StormCooldownMinutes;
            return elapsed >= 0 && elapsed < cooldownTicks;
        }

        /// <summary>优先取当前查看的玩家地图，其次取任意玩家殖民地地图；都没有时返回 null。</summary>
        private static Map ResolvePlayerMap()
        {
            if (Find.CurrentMap != null && Find.CurrentMap.IsPlayerHome)
                return Find.CurrentMap;
            return Find.AnyPlayerHomeMap;
        }

        /// <summary>
        /// 按原版 IncidentWorker_Flashstorm 的方式注册闪电风暴游戏条件；已在生效时跳过重复生成。
        /// 直接注册条件可绕过故事叙述者的禁用条件，保证彩蛋必定触发。
        /// </summary>
        /// <returns>实际生成了新的闪电风暴时返回 true；已有风暴激活时返回 false。</returns>
        private static bool SpawnFlashstorm(Map map)
        {
            if (map.gameConditionManager.ConditionIsActive(GameConditionDefOf.Flashstorm))
            {
                RALogger.Debug(RALogModule.Options, "闪电风暴已在进行中，跳过重复生成。");
                return false;
            }

            IncidentDef incident = DefDatabase<IncidentDef>.GetNamed(FlashstormIncidentDefName);
            int durationTicks = Mathf.RoundToInt(incident.durationDays.RandomInRange * GenDate.TicksPerDay);
            GameCondition_Flashstorm condition =
                (GameCondition_Flashstorm)GameConditionMaker.MakeCondition(GameConditionDefOf.Flashstorm, durationTicks);
            map.gameConditionManager.RegisterCondition(condition);

            if (map.weatherManager.curWeather.rainRate > RainRestartThreshold)
                map.weatherDecider.StartNextWeather();

            return true;
        }
    }
}
