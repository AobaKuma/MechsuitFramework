using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 随地上下机的参数（§3）
    public class CapabilityProps_FieldBoarding : CapabilityProps
    {
        // 没有龙门架协助时的上下机时间倍率
        public float boardingTimeFactor = 2f;

        public override IEnumerable<string> ConfigErrors(Def parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (boardingTimeFactor <= 0f) yield return $"{parentDef?.defName}: boardingTimeFactor must be greater than 0";
        }
    }

    // 随地上下机（功能 A）：驾驶员可以在野外把机体停成 3×3 的停机体，之后再登机。
    // 同时带永久锁定时以永久锁定为准，不显示原地下机。
    public class CapabilityWorker_FieldBoarding : CapabilityWorker
    {
        private static readonly CapabilityProps_FieldBoarding Defaults = new();

        public static CapabilityProps_FieldBoarding PropsOf(CapabilitySet set)
        {
            return set != null && set.TryGet(CapabilityDefOf.MF_Cap_FieldBoarding, out CapabilityProps_FieldBoarding props) ? props : Defaults;
        }

        public override float BoardingTimeFactor(Pawn pilot, BoardingContext context, CapabilitySet set)
        {
            return context is BoardingContext.Field or BoardingContext.BoardDrone ? PropsOf(set).boardingTimeFactor : 1f;
        }

        public override IEnumerable<Gizmo> GetPilotGizmos(Pawn pilot, Exosuit_Core core, CapabilitySet set)
        {
            if (pilot == null || !pilot.Spawned || !pilot.IsColonistPlayerControlled) yield break;
            if (set.Has(CapabilityDefOf.MF_Cap_PermanentLink)) yield break;

            Command_FieldDismount command = new(pilot)
            {
                defaultLabel = "MF_FieldDismount".Translate(),
                defaultDesc = "MF_FieldDismount_Desc".Translate(),
                icon = Resources.GetOutIcon,
                action = () => MechUtility.ConfirmGearOffThen(pilot, () => FieldDockUtility.OrderDismount(pilot)),
            };
            AcceptanceReport report = FieldDockUtility.CanDismount(pilot);
            if (!report) command.Disable(report.Reason);
            yield return command;
        }
    }

    // 悬停时预览停机位置
    public class Command_FieldDismount : Command_Action
    {
        private readonly Pawn pilot;

        public Command_FieldDismount(Pawn pilot)
        {
            this.pilot = pilot;
        }

        public override void GizmoUpdateOnMouseover()
        {
            base.GizmoUpdateOnMouseover();
            if (pilot == null || !pilot.Spawned) return;
            if (FieldDockUtility.TryFindSpot(pilot, out IntVec3 center))
            {
                GenDraw.DrawFieldEdges([.. FieldDockUtility.RectAt(center).Cells], Color.white);
            }
        }
    }
}
