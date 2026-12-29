using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 生成链路修正：
    /// - PawnGenerator.GenerateTraits / GenerateSkills：把 GrowthUtility.IsGrowthBirthday 换成按 pawn 判定，
    ///   并把 GenerateSkills 的儿童分支门槛 13 换成 07 成长结束节点；
    /// - GenerateTraits 后缀：M3 &lt; 13 的命中外星青年（如显式 13 压缩后 M3 = 9）补齐性取向特质；
    /// - TryGenerateSexualityTraitFor：命中外星在 M3 前拒绝发放性取向特质；
    /// - ChoiceLetter_GrowthMoment.MakeChoices：命中外星在 M3 成长时刻补发（等价原版 13 岁）。
    /// </summary>
    public static class Patch_AlienGrowthGeneration
    {
        /// <summary>原版成长时刻判定（仅认 7 / 10 / 13）。</summary>
        private static readonly MethodInfo VanillaIsGrowthBirthday =
            AccessTools.Method(typeof(GrowthUtility), nameof(GrowthUtility.IsGrowthBirthday));

        /// <summary>07 按 pawn 判定成长时刻的助手。</summary>
        private static readonly MethodInfo PawnAwareIsGrowthBirthday =
            AccessTools.Method(typeof(LTGrowthUtility), nameof(LTGrowthUtility.IsGrowthBirthdayForPawn));

        /// <summary>07 成长结束年龄助手（命中外星 M3，其余 13）。</summary>
        private static readonly MethodInfo GrowthEndAgeForMethod =
            AccessTools.Method(typeof(LTGrowthUtility), nameof(LTGrowthUtility.GetGrowthEndAgeFor));

        /// <summary>
        /// 把 GenerateTraits 中 GrowthUtility.IsGrowthBirthday(age) 的调用替换为
        /// LTGrowthUtility.IsGrowthBirthdayForPawn(age, pawn)（调用前压入 ldarg.0）。
        /// 原方法见 Verse/PawnGenerator.cs#L1444-L1536。
        /// </summary>
        [HarmonyPatch(typeof(PawnGenerator), "GenerateTraits")]
        public static class Patch_GenerateTraits
        {
            /// <summary>IL 替换：在每个原版成长时刻调用前插入 pawn 参数并改调 07 助手。</summary>
            public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                foreach (CodeInstruction instruction in instructions)
                {
                    if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, VanillaIsGrowthBirthday))
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Call, PawnAwareIsGrowthBirthday);
                        continue;
                    }
                    yield return instruction;
                }
            }

            /// <summary>
            /// 后缀：Biotech 激活时原版仅在 AgeBiologicalYears ≥ 13 才调用 TryGenerateSexualityTraitFor，
            /// 命中外星 M3 &lt; 13 时（如显式 13 压缩后的 M3 = 9）为 M3 ≤ 年龄 &lt; 13 的生成青年补发；
            /// ≥ 13 时原版已调用，不重复掷骰。
            /// </summary>
            [HarmonyPostfix]
            public static void Postfix(Pawn pawn, PawnGenerationRequest request)
            {
                if (!ModsConfig.BiotechActive || pawn == null)
                    return;

                if (!LTGrowthUtility.TryGetNodes(pawn, out LTGrowthUtility.GrowthNodes nodes))
                    return;

                int childStageEndAge = (int)LTConstants.HumanChildStageEndAge;
                int age = pawn.ageTracker.AgeBiologicalYears;
                if (age < nodes.Moment3Age || age >= childStageEndAge)
                    return;

                PawnGenerator.TryGenerateSexualityTraitFor(pawn, request.AllowGay);
            }
        }

        /// <summary>
        /// 修正 GenerateSkills：
        /// 1) 儿童成长分支的年龄比较 AgeBiologicalYears &lt; 13 替换为 &lt; GetGrowthEndAgeFor(pawn)（命中外星 M3）；
        /// 2) 循环内 GrowthUtility.IsGrowthBirthday 改调按 pawn 判定的助手。
        /// 原方法见 Verse/PawnGenerator.cs#L1852-L1960。
        /// </summary>
        [HarmonyPatch(typeof(PawnGenerator), "GenerateSkills")]
        public static class Patch_GenerateSkills
        {
            /// <summary>IL 替换：改写年龄分支常量与成长时刻调用。</summary>
            public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> list = new List<CodeInstruction>(instructions);
                int childEndAge = (int)LTConstants.HumanChildStageEndAge;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction instruction = list[i];

                    if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, VanillaIsGrowthBirthday))
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Call, PawnAwareIsGrowthBirthday);
                        continue;
                    }

                    // IL 序列：ldloc.3 / ldc.i4.s 13 / bge.s（ageBiologicalYears < 13 分支）。
                    bool isChildEndConstant = instruction.opcode == OpCodes.Ldc_I4_S
                        && IsIntOperand(instruction.operand, childEndAge)
                        && i > 0
                        && IsLocalIndex3(list[i - 1]);
                    if (isChildEndConstant)
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Call, GrowthEndAgeForMethod);
                        continue;
                    }

                    yield return instruction;
                }
            }

            /// <summary>判断指令是否为读取局部变量 3（ldloc.3 或 ldloc.s 3）。</summary>
            private static bool IsLocalIndex3(CodeInstruction instruction)
            {
                if (instruction.opcode == OpCodes.Ldloc_3)
                    return true;
                return instruction.opcode == OpCodes.Ldloc_S && IsIntOperand(instruction.operand, 3);
            }

            /// <summary>兼容不同 Harmony 版本对 ldc.i4.s / ldloc.s 操作数存储为 sbyte、byte 或 int。</summary>
            private static bool IsIntOperand(object? operand, int expected)
            {
                switch (operand)
                {
                    case sbyte sbyteValue:
                        return sbyteValue == expected;
                    case byte byteValue:
                        return byteValue == expected;
                    case int intValue:
                        return intValue == expected;
                    default:
                        return false;
                }
            }
        }

        /// <summary>性取向特质发放门控：命中外星在生物年龄未到 M3 时拒绝（原版按 13 岁判断）。</summary>
        [HarmonyPatch(typeof(PawnGenerator), nameof(PawnGenerator.TryGenerateSexualityTraitFor))]
        public static class Patch_SexualityTraitGate
        {
            /// <summary>前缀：命中外星且 AgeBiologicalYears &lt; M3 时跳过原版发放。</summary>
            public static bool Prefix(Pawn pawn)
            {
                return !(LTGrowthUtility.TryGetNodes(pawn, out LTGrowthUtility.GrowthNodes nodes)
                    && pawn.ageTracker.AgeBiologicalYears < nodes.Moment3Age);
            }
        }

        /// <summary>成长时刻选择完成后的补发：命中外星在 M3 生日选择时获得性取向特质。</summary>
        [HarmonyPatch(typeof(ChoiceLetter_GrowthMoment), nameof(ChoiceLetter_GrowthMoment.MakeChoices))]
        public static class Patch_MakeChoicesSexuality
        {
            /// <summary>后缀：选择已生效且当前年龄为 M3 时补发；原版 13 岁判断命中外星时已被门控拦截。</summary>
            public static void Postfix(ChoiceLetter_GrowthMoment __instance)
            {
                if (!__instance.choiceMade)
                    return;

                Pawn pawn = __instance.pawn;
                if (pawn == null || pawn.DestroyedOrNull())
                    return;

                if (!LTGrowthUtility.TryGetNodes(pawn, out LTGrowthUtility.GrowthNodes nodes))
                    return;

                if (pawn.ageTracker.AgeBiologicalYears == nodes.Moment3Age)
                    PawnGenerator.TryGenerateSexualityTraitFor(pawn, true);
            }
        }
    }
}
