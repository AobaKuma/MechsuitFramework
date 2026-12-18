using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 驾驶员不下机，站进龙门架等待修理、装弹、治疗与手术（§2.2）。
    // 不预约龙门架本身：修理和装弹的工作需要预约它。
    public class JobDriver_DockAtGantry : JobDriver
    {
        private const int CheckInterval = 250;
        // 玩家下令对接后，没事做也先等一阵子再离开，留时间安排更换模块等工作
        private const int OrderedGraceTicks = 2500;

        private int idleTicks;
        private bool hadWork;

        protected Building_MaintenanceBay Bay => job.GetTarget(TargetIndex.A).Thing as Building_MaintenanceBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            AcceptanceReport report = Bay?.CanDock(pawn) ?? false;
            if (!report && errorOnFailed && !report.Reason.NullOrEmpty())
            {
                Messages.Message(report.Reason, pawn, MessageTypeDefOf.RejectInput, false);
            }
            return report;
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !Bay.CanDock(pawn));

            yield return Toils_Goto.GotoThing(TargetIndex.A, Bay.DockCell);

            Toil dock = ToilMaker.MakeToil("DockAtGantry");
            dock.initAction = () =>
            {
                pawn.pather?.StopDead();
                Bay.Notify_PilotDocked(pawn);
            };
            dock.tickIntervalAction = delta =>
            {
                Building_MaintenanceBay bay = Bay;
                pawn.rotationTracker.FaceCell(bay.Position + bay.Rotation.FacingCell);
                if (!pawn.IsHashIntervalTick(CheckInterval, delta)) return;
                if (ShouldLeave(bay))
                {
                    EndJobWith(JobCondition.Succeeded);
                }
            };
            dock.defaultCompleteMode = ToilCompleteMode.Never;
            dock.handlingFacing = true;
            dock.AddFinishAction(() =>
            {
                // 倒地（手术麻醉等）的驾驶员躺在龙门架上仍算对接，不解除
                if (!pawn.Downed) Bay?.Notify_PilotUndocked(pawn);
            });
            yield return dock;
        }

        private bool ShouldLeave(Building_MaintenanceBay bay)
        {
            // 饿坏或累坏时先离开处理需求
            if (pawn.needs?.food != null && pawn.needs.food.CurCategory >= HungerCategory.UrgentlyHungry) return true;
            if (pawn.needs?.rest != null && pawn.needs.rest.CurCategory >= RestCategory.VeryTired) return true;
            if (!ExosuitSettings.Instance.autoUndockWhenDone) return false;
            if (!bay.DockedPilotDone(pawn))
            {
                hadWork = true;
                return false;
            }
            if (hadWork || !job.playerForced) return true;
            idleTicks += CheckInterval;
            return idleTicks >= OrderedGraceTicks;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref idleTicks, "idleTicks", 0);
            Scribe_Values.Look(ref hadWork, "hadWork", false);
        }

        public override string GetReport()
        {
            return Bay != null && Bay.DockedPilot == pawn ? "MF_DockedReport".Translate(Bay.LabelShort) : base.GetReport();
        }
    }
}
