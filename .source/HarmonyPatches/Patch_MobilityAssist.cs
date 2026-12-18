using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 行动辅助（§5.1）：能力下限。hediff 救不了 Moving = 0 的情况（原版算到 0 就不再套用加成），所以在最后补上。
    [HarmonyPatch(typeof(PawnCapacityUtility), nameof(PawnCapacityUtility.CalculateCapacityLevel))]
    internal static class Patch_PawnCapacityUtility_CalculateCapacityLevel
    {
        private class CapacityImpactorFrame : PawnCapacityUtility.CapacityImpactor
        {
            public override bool IsDirect => false;

            public override string Readable(Pawn pawn) => CapabilityDefOf.MF_Cap_MobilityAssist.LabelCap;
        }

        static void Postfix(HediffSet diffSet, PawnCapacityDef capacity, List<PawnCapacityUtility.CapacityImpactor> impactors, bool forTradePrice, ref float __result)
        {
            if (__result >= 1f || forTradePrice || MobilityAssistUtility.suppressFloors) return;
            if (!CapabilityProps_MobilityAssist.CanHaveFloor(capacity)) return;
            Pawn pawn = diffSet?.pawn;
            if (pawn?.apparel == null || !pawn.TryGetExosuitCore(out Exosuit_Core core)) return;
            float floor = CapabilityWorker_MobilityAssist.FloorFor(core.Capabilities, capacity);
            if (floor <= __result) return;
            // 昏迷的人不能驾驶
            if (!pawn.health.capacities.CanBeAwake) return;
            __result = floor;
            impactors?.Add(new CapacityImpactorFrame());
        }
    }

    // 缺肢穿戴：只在检查或穿戴「行动辅助」机体的模块时放宽。
    // 排在最前面，其他模组加在同一个方法上的限制（例如 HAR 的种族限制）之后照常收紧。
    [HarmonyPatch(typeof(ApparelUtility), nameof(ApparelUtility.HasPartsToWear))]
    internal static class Patch_ApparelUtility_HasPartsToWear
    {
        [HarmonyPriority(Priority.First)]
        static void Postfix(Pawn p, ThingDef apparel, ref bool __result)
        {
            if (__result || p == null || p != MobilityAssistUtility.ignoreMissingPartsFor) return;
            if (apparel?.GetCompProperties<CompProperties_ExosuitModule>() != null) __result = true;
        }
    }

    // 驾驶中断肢时，原版会直接删掉没有对应部位的衣物。模块是锁在机体上的，不会因此凭空消失。
    [HarmonyPatch(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Notify_LostBodyPart))]
    internal static class Patch_Pawn_ApparelTracker_Notify_LostBodyPart
    {
        static void Prefix(Pawn ___pawn, out Pawn __state)
        {
            __state = MobilityAssistUtility.ignoreMissingPartsFor;
            if (___pawn.PawnWearingExosuitCore()) MobilityAssistUtility.ignoreMissingPartsFor = ___pawn;
        }

        static Exception Finalizer(Exception __exception, Pawn __state)
        {
            MobilityAssistUtility.ignoreMissingPartsFor = __state;
            return __exception;
        }
    }
}
