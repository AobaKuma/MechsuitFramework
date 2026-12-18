using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 把无法行动的驾驶员送上龙门架（§5.2）。同一个类别注册成两个 WorkGiverDef：搬运与医生。
    public class WorkGiver_CarryPilotToGantry : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);

        public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            foreach (Building_MaintenanceBay bay in pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_MaintenanceBay>())
            {
                if (bay.PilotToFetch != null) yield return bay;
            }
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (t is not Building_MaintenanceBay bay || t.IsForbidden(pawn)) return false;
            Pawn pilot = bay.PilotToFetch;
            if (pilot == null || pilot == pawn) return false;
            if (!forced && (pilot.IsForbidden(pawn) || GenAI.EnemyIsNear(pilot, 25f))) return false;
            return AssistedBoardingUtility.CanCarry(pawn, pilot, bay, forced);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Building_MaintenanceBay bay = t as Building_MaintenanceBay;
            Pawn pilot = bay?.PilotToFetch;
            return pilot == null ? null : AssistedBoardingUtility.MakeCarryJob(pilot, bay);
        }
    }

    public class JobDriver_CarryPilotToGantry : JobDriver
    {
        private const TargetIndex BayInd = TargetIndex.A;
        private const TargetIndex PilotInd = TargetIndex.B;

        private Building_MaintenanceBay Bay => job.GetTarget(BayInd).Thing as Building_MaintenanceBay;
        private Pawn Pilot => job.GetTarget(PilotInd).Thing as Pawn;

        // 操作的是搬运者，所以不看驾驶员自己的登机速度
        private int BoardingTicks => MechUtility.GetBoardingTicks(Pilot, Bay?.Core, BoardingContext.Assisted, Bay, pawn);

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(Bay, job, errorOnFailed: errorOnFailed) && pawn.Reserve(Pilot, job, errorOnFailed: errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(PilotInd);
            this.FailOnDespawnedNullOrForbidden(BayInd);
            this.FailOnAggroMentalState(PilotInd);
            // 完整的条件在搬起来之前和装上机体之前检查，这里只看随时可能改变的部分
            this.FailOn(() => Bay == null || !Bay.OffersAssistedBoarding);

            Toil goToBay = Toils_Goto.GotoThing(BayInd, PathEndMode.InteractionCell)
                .FailOn(() => !pawn.IsCarryingPawn(Pilot));

            yield return Toils_Jump.JumpIf(goToBay, () => pawn.IsCarryingPawn(Pilot));
            yield return Toils_Goto.GotoThing(PilotInd, PathEndMode.ClosestTouch)
                .FailOnDespawnedNullOrForbidden(PilotInd)
                .FailOn(() => !AssistedBoardingUtility.NeedsAssist(Pilot))
                .FailOnSomeonePhysicallyInteracting(PilotInd);
            yield return Toils_General.Do(() => CheckOrFail(true));
            yield return Toils_Haul.StartCarryThing(PilotInd);
            yield return goToBay;

            Toil board = Toils_General.WaitWith(BayInd, BoardingTicks, true, true, face: BayInd);
            board.FailOnCannotTouch(BayInd, PathEndMode.InteractionCell);
            board.FailOn(() => !pawn.IsCarryingPawn(Pilot));
            board.handlingFacing = true;
            yield return board;

            yield return Toils_General.Do(() =>
            {
                Pawn pilot = Pilot;
                Building_MaintenanceBay bay = Bay;
                if (!CheckOrFail(false)) return;
                if (!pawn.carryTracker.TryDropCarriedThing(bay.DockCell, ThingPlaceMode.Direct, out _)
                    && !pawn.carryTracker.TryDropCarriedThing(bay.DockCell, ThingPlaceMode.Near, out _)) return;
                bay.GearUpAssisted(pilot);
            });
        }

        private bool CheckOrFail(bool requireNeed)
        {
            AcceptanceReport report = Bay.CanAssistBoard(Pilot, requireNeed);
            if (report) return true;
            if (!report.Reason.NullOrEmpty()) Messages.Message(report.Reason, Pilot, MessageTypeDefOf.RejectInput, false);
            EndJobWith(JobCondition.Incompletable);
            return false;
        }
    }
}
