using RimWorld;
using UnityEngine;
using Verse;

namespace RomanceAgePatch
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
            Map map = ResolvePlayerMap();
            if (map == null)
            {
                RALogger.Warn(RALogModule.Options, "没有可用的玩家地图，闪电风暴未生成。");
                return;
            }

            SpawnFlashstorm(map);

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
        private static void SpawnFlashstorm(Map map)
        {
            if (map.gameConditionManager.ConditionIsActive(GameConditionDefOf.Flashstorm))
            {
                RALogger.Debug(RALogModule.Options, "闪电风暴已在进行中，跳过重复生成。");
                return;
            }

            IncidentDef incident = DefDatabase<IncidentDef>.GetNamed(FlashstormIncidentDefName);
            int durationTicks = Mathf.RoundToInt(incident.durationDays.RandomInRange * GenDate.TicksPerDay);
            GameCondition_Flashstorm condition =
                (GameCondition_Flashstorm)GameConditionMaker.MakeCondition(GameConditionDefOf.Flashstorm, durationTicks);
            map.gameConditionManager.RegisterCondition(condition);

            if (map.weatherManager.curWeather.rainRate > RainRestartThreshold)
                map.weatherDecider.StartNextWeather();
        }
    }
}
