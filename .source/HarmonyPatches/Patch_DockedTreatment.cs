using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 对接中的驾驶员视同躺在病床上（§2.2）：可以被治疗、动手术。
    // 原版的治疗与手术都要求人形 pawn 在床上，而穿着机体的 pawn 被 RestUtility_CanUseBedNow 挡在床外。
    public static class DockedTreatmentUtility
    {
        // 驾驶员对接在可治疗（canTreat）的龙门架上时返回该龙门架
        public static Building_MaintenanceBay TreatmentBayFor(Pawn patient)
        {
            if (patient == null || !patient.Spawned || patient.apparel == null) return null;
            if (!patient.PawnWearingExosuitCore()) return null;
            List<Thing> things = patient.Map.thingGrid.ThingsListAtFast(patient.Position);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building_MaintenanceBay bay && bay.Ext.CanTreat && bay.DockedPilot == patient)
                {
                    return bay;
                }
            }
            return null;
        }

        // 对接能处理的医疗需求：需要包扎，或有该做的手术（且有空闲医生）。
        // 不含已包扎、正在痊愈的卧床休养：对接不提供休养，否则会在离开与再对接之间来回。
        public static bool NeedsTreatmentDock(Pawn pawn)
        {
            if (pawn?.health == null) return false;
            return HealthAIUtility.ShouldBeTendedNowByPlayer(pawn) || HealthAIUtility.ShouldHaveSurgeryDoneNow(pawn);
        }

        // 受伤的驾驶员自己去对接治疗：回传对接工作，没有需要或找不到龙门架时回传 null
        public static Job TryMakeTreatmentDockJob(Pawn pawn)
        {
            if (!ExosuitSettings.Instance.autoDockForTreatment) return null;
            if (pawn == null || !pawn.Spawned || pawn.Downed) return null;
            if (pawn.Faction != Faction.OfPlayer || pawn.HostFaction != null) return null;
            if (!pawn.PawnWearingExosuitCore()) return null;
            if (!NeedsTreatmentDock(pawn)) return null;
            Building_MaintenanceBay bay = Building_MaintenanceBay.FindTreatmentBayFor(pawn);
            if (bay == null) return null;
            return JobMaker.MakeJob(JobDefOf.WG_DockAtGantry, bay);
        }
    }

    // 原版的病人工作（紧急治疗、治疗、休养）与倒地爬行都经过 JobGiver_PatientGoToBed。
    // 穿着机体的 pawn 不能上床，原本一律回传 null；这里改成去可治疗的龙门架对接。
    [HarmonyPatch(typeof(JobGiver_PatientGoToBed), "TryGiveJob")]
    internal static class Patch_JobGiver_PatientGoToBed_AutoDock
    {
        static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null) return;
            Job job = DockedTreatmentUtility.TryMakeTreatmentDockJob(pawn);
            if (job != null) __result = job;
        }
    }

    [HarmonyPatch(typeof(WorkGiver_Tend), nameof(WorkGiver_Tend.GoodLayingStatusForTend))]
    internal static class Patch_WorkGiver_Tend_GoodLayingStatusForTend
    {
        static void Postfix(Pawn patient, ref bool __result)
        {
            if (!__result && DockedTreatmentUtility.TreatmentBayFor(patient) != null)
            {
                __result = true;
            }
        }
    }

    // CurrentlyUsableForBills 与 UsableForBillsAfterFueling 都补：后者只是转呼叫前者，可能被 JIT 内联
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.CurrentlyUsableForBills))]
    internal static class Patch_Pawn_CurrentlyUsableForBills
    {
        static bool Prefix(Pawn __instance, ref bool __result)
        {
            if (DockedTreatmentUtility.TreatmentBayFor(__instance) == null) return true;
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.UsableForBillsAfterFueling))]
    internal static class Patch_Pawn_UsableForBillsAfterFueling
    {
        static bool Prefix(Pawn __instance, ref bool __result)
        {
            if (DockedTreatmentUtility.TreatmentBayFor(__instance) == null) return true;
            __result = true;
            return false;
        }
    }

    // 手术成功率原本乘上病床的 SurgerySuccessChanceFactor，对接时改乘龙门架的（同样受房间清洁度、光照影响）
    [HarmonyPatch(typeof(SurgeryOutcomeComp_BedAndRoomQuality), nameof(SurgeryOutcomeComp_BedAndRoomQuality.Affects))]
    internal static class Patch_SurgeryOutcome_BedAndRoomQuality_Affects
    {
        static void Postfix(RecipeDef recipe, Pawn patient, ref bool __result)
        {
            if (!__result && !recipe.surgeryIgnoreEnvironment && DockedTreatmentUtility.TreatmentBayFor(patient) != null)
            {
                __result = true;
            }
        }
    }

    [HarmonyPatch(typeof(SurgeryOutcomeComp_BedAndRoomQuality), nameof(SurgeryOutcomeComp_BedAndRoomQuality.AffectQuality))]
    internal static class Patch_SurgeryOutcome_BedAndRoomQuality_AffectQuality
    {
        static bool Prefix(Pawn patient, ref float quality)
        {
            if (patient.InBed()) return true;
            Building_MaintenanceBay bay = DockedTreatmentUtility.TreatmentBayFor(patient);
            if (bay == null) return true;
            quality *= bay.GetStatValue(StatDefOf.SurgerySuccessChanceFactor);
            return false;
        }
    }
}
