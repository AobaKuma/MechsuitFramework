using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 右键已出击的无人机：登机（§6.3）
    public class FloatMenuOptionProvider_BoardDrone : FloatMenuOptionProvider
    {
        public override bool Drafted => true;
        public override bool Undrafted => true;
        public override bool Multiselect => false;
        public override bool RequiresManipulation => true;

        public override bool TargetPawnValid(Pawn pawn, FloatMenuContext context)
        {
            return base.TargetPawnValid(pawn, context) && pawn.Spawned && DroneUtility.IsDrone(pawn) && pawn.Faction == Faction.OfPlayer;
        }

        public override FloatMenuOption GetSingleOptionFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn pilot = context.FirstSelectedPawn;
            string label = "MF_BoardDrone".Translate(clickedPawn.LabelShort);
            AcceptanceReport report = DroneUtility.CanBoard(pilot, clickedPawn);
            if (!report) return report.Reason.NullOrEmpty() ? null : new FloatMenuOption(label + ": " + report.Reason, null);
            if (!pilot.CanReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
            {
                return new FloatMenuOption(label + ": " + "NoPath".Translate().CapitalizeFirst(), null);
            }
            return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(label, () =>
            {
                MechUtility.ConfirmBoardingThen(pilot, clickedPawn.Capabilities(), () => DroneUtility.OrderBoard(pilot, clickedPawn));
            }, MenuOptionPriority.High, null, clickedPawn), pilot, clickedPawn);
        }
    }
}
