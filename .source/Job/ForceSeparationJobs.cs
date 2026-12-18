using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 医生：把永久锁定的驾驶员从机体里分离出来（§4）
    public class WorkGiver_ForceSeparatePilot : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);

        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            foreach (Building_MaintenanceBay bay in pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_MaintenanceBay>())
            {
                if (bay.SeparationPilot != null) yield return bay;
            }
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (t is not Building_MaintenanceBay bay || t.IsForbidden(pawn)) return false;
            Pawn pilot = bay.SeparationPilot;
            if (pilot == null || pilot == pawn || !bay.CanForceSeparate(pilot)) return false;
            return pawn.CanReserve(bay, ignoreOtherReservations: forced) && pawn.CanReserve(pilot, ignoreOtherReservations: forced);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            Pawn pilot = (t as Building_MaintenanceBay)?.SeparationPilot;
            return pilot == null ? null : JobMaker.MakeJob(JobDefOf.WG_ForceSeparateAtGantry, t, pilot);
        }
    }

    public class JobDriver_ForceSeparateAtGantry : JobDriver
    {
        private const TargetIndex BayInd = TargetIndex.A;
        private const TargetIndex PilotInd = TargetIndex.B;

        private Building_MaintenanceBay Bay => job.GetTarget(BayInd).Thing as Building_MaintenanceBay;
        private Pawn Pilot => job.GetTarget(PilotInd).Thing as Pawn;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(Bay, job, errorOnFailed: errorOnFailed) && pawn.Reserve(Pilot, job, errorOnFailed: errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(BayInd);
            // 取消请求，或驾驶员离开对接
            this.FailOn(() => Pilot == null || Bay.SeparationPilot != Pilot);

            yield return Toils_Goto.GotoThing(BayInd, PathEndMode.Touch);

            Toil work = ToilMaker.MakeToil("ForceSeparate");
            work.tickIntervalAction = delta =>
            {
                Pawn actor = work.actor;
                actor.rotationTracker.FaceTarget(Pilot);
                actor.skills?.Learn(SkillDefOf.Medicine, 0.1f * delta);
                float speed = actor.GetStatValue(StatDefof.MedicalOperationSpeed) * Bay.GetStatValue(StatDefOf.WorkTableWorkSpeedFactor);
                Building_MaintenanceBay bay = Bay;
                bay.AddSeparationWork(speed * delta, actor);
                // 成功或失败都结束这一次工作
                if (bay.SeparationPilot == null)
                {
                    // 离开机体就倒地的驾驶员：接着送他上床
                    Pawn pilot = Pilot;
                    if (pilot.Downed) AssistedBoardingUtility.TryQueueRescue(actor, pilot);
                    actor.jobs.EndCurrentJob(JobCondition.Succeeded);
                }
            };
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.handlingFacing = true;
            work.activeSkill = () => SkillDefOf.Medicine;
            work.FailOnCannotTouch(BayInd, PathEndMode.Touch);
            work.WithProgressBar(BayInd, () => Bay.SeparationProgress);
            work.WithEffect(EffecterDefOf.ConstructMetal, BayInd);
            yield return work;
        }
    }
}
