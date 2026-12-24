using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 右键倒地、没穿机体的自家人：送上龙门架登机（§5.2），用法同原版的「救援」
    public class FloatMenuOptionProvider_AssistBoarding : FloatMenuOptionProvider
    {
        public override bool Drafted => true;
        public override bool Undrafted => true;
        public override bool Multiselect => false;
        public override bool RequiresManipulation => true;
        public override bool MechanoidCanDo => true;

        public override bool TargetPawnValid(Pawn pawn, FloatMenuContext context)
        {
            // 原版对 ClickedPawns 不检查 Spawned：被容器装着或被扛着的人没有地图
            return base.TargetPawnValid(pawn, context) && pawn.Spawned && pawn.Faction == Faction.OfPlayer && pawn.RaceProps.Humanlike
                && pawn.apparel != null && !pawn.PawnWearingExosuitCore() && AssistedBoardingUtility.NeedsAssist(pawn);
        }

        public override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn carrier = context.FirstSelectedPawn;
            Building_MaintenanceBay bay = AssistedBoardingUtility.FindBayFor(clickedPawn, carrier, out AcceptanceReport report);
            string label = "MF_CarryToGantry".Translate(clickedPawn.LabelShort);
            if (bay == null)
            {
                // 没有适用的机体时不显示，避免每个倒地的人都多一行
                return report.Reason.NullOrEmpty() ? null : new FloatMenuOption(label + ": " + report.Reason, null);
            }
            return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, () =>
            {
                MechUtility.ConfirmBoardingThen(clickedPawn, bay, () =>
                    carrier.jobs.TryTakeOrderedJob(AssistedBoardingUtility.MakeCarryJob(clickedPawn, bay), JobTag.Misc));
            }, MenuOptionPriority.RescueOrCapture, null, clickedPawn), carrier, clickedPawn);
        }
    }
}
