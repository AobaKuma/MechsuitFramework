// 当白昼倾坠之时
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 把瘫痪机体送到最近的空龙门架（§7.4）
    public class WorkGiver_HaulDisabledFrame : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.ClosestTouch;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            return pawn.Map.listerThings.ThingsOfDef(ThingDefOf.MF_DisabledFrame);
        }

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            return !pawn.Map.listerThings.AnyThingWithDef(ThingDefOf.MF_DisabledFrame);
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (t is not DisabledFrame frame) return false;
            AcceptanceReport r = DisabledFrameUtility.CanHaul(pawn, frame, forced);
            if (!r)
            {
                if (!r.Reason.NullOrEmpty()) JobFailReason.Is(r.Reason);
                return false;
            }
            if (DisabledFrameUtility.FindBayFor(pawn, frame, forced) == null)
            {
                JobFailReason.Is("MF_NoGantryForFrame".Translate());
                return false;
            }
            return true;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (t is not DisabledFrame frame) return null;
            Building_MaintenanceBay bay = DisabledFrameUtility.FindBayFor(pawn, frame, forced);
            if (bay == null) return null;
            Job job = JobMaker.MakeJob(JobDefOf.WG_HaulDisabledFrame, frame, bay);
            job.count = 1;
            return job;
        }
    }

    public class JobDriver_HaulDisabledFrame : JobDriver
    {
        private DisabledFrame Frame => job.GetTarget(TargetIndex.A).Thing as DisabledFrame;
        private Building_MaintenanceBay Bay => job.GetTarget(TargetIndex.B).Thing as Building_MaintenanceBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.GetTarget(TargetIndex.A), job, 1, -1, null, errorOnFailed)
                && pawn.Reserve(job.GetTarget(TargetIndex.B), job, 1, -1, null, errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            this.FailOnDespawnedOrNull(TargetIndex.B);
            this.FailOn(() => Bay == null || !Bay.CanReceiveFrame(Frame).Accepted);

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch)
                .FailOnSomeonePhysicallyInteracting(TargetIndex.A)
                .FailOnForbidden(TargetIndex.A);
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.InteractionCell);

            Toil deliver = ToilMaker.MakeToil("DeliverDisabledFrame");
            deliver.initAction = () =>
            {
                if (pawn.carryTracker.CarriedThing is not DisabledFrame frame) return;
                pawn.carryTracker.innerContainer.Remove(frame);
                Bay.AcceptDisabledFrame(frame);
            };
            deliver.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return deliver;
        }
    }

    // 原地拆解回收（×0.5）
    public class JobDriver_SalvageDisabledFrame : JobDriver
    {
        private const int BaseWork = 300;
        private const int WorkPerModule = 120;

        private float workDone;

        private DisabledFrame Frame => job.GetTarget(TargetIndex.A).Thing as DisabledFrame;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.GetTarget(TargetIndex.A), job, 1, -1, null, errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch);

            Toil work = ToilMaker.MakeToil("SalvageDisabledFrame");
            work.initAction = () => workDone = 0f;
            work.tickIntervalAction = interval =>
            {
                Pawn actor = work.actor;
                actor.skills?.Learn(SkillDefOf.Crafting, 0.08f * interval);
                workDone += actor.GetStatValue(StatDefOf.WorkSpeedGlobal) * interval;
                if (workDone >= TotalWork)
                {
                    Frame.SalvageInPlace();
                    ReadyForNextToil();
                }
            };
            work.WithProgressBar(TargetIndex.A, () => workDone / TotalWork);
            work.WithEffect(EffecterDefOf.ConstructMetal, TargetIndex.A);
            work.FailOnCannotTouch(TargetIndex.A, PathEndMode.ClosestTouch);
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.activeSkill = () => SkillDefOf.Crafting;
            yield return work;
        }

        private float TotalWork => BaseWork + WorkPerModule * (Frame?.Modules.Count ?? 0);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref workDone, "workDone", 0f);
        }
    }

    // 破解龙门架上的敌方机体（§7.5）
    public class WorkGiver_HackCapturedFrame : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            return pawn.Map.GetMapBays().Where(b => b.HackLocked).Cast<Thing>();
        }

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            return !pawn.Map.GetMapBays().Any(b => b.HackLocked);
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return t is Building_MaintenanceBay bay && bay.HackLocked && !bay.IsForbidden(pawn) && !bay.IsBurning()
                && pawn.CanReserve(bay, 1, -1, null, forced);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return JobMaker.MakeJob(JobDefOf.WG_HackCapturedFrame, t);
        }
    }

    public class JobDriver_HackCapturedFrame : JobDriver
    {
        private Building_MaintenanceBay Bay => job.GetTarget(TargetIndex.A).Thing as Building_MaintenanceBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.GetTarget(TargetIndex.A), job, 1, -1, null, errorOnFailed);
        }

        // 工艺 0 级 ×0.5、8 级 ×1.1、20 级 ×2.0
        public static float HackSpeed(Pawn pawn)
        {
            int level = pawn.skills?.GetSkill(SkillDefOf.Crafting)?.Level ?? 0;
            return pawn.GetStatValue(StatDefOf.WorkSpeedGlobal) * (0.5f + 0.075f * level);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => Bay == null || !Bay.HackLocked);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);

            Toil hack = ToilMaker.MakeToil("HackCapturedFrame");
            hack.tickIntervalAction = interval =>
            {
                Pawn actor = hack.actor;
                actor.rotationTracker.FaceTarget(Bay);
                actor.skills?.Learn(SkillDefOf.Crafting, 0.08f * interval);
                Bay.AddHackWork(HackSpeed(actor) * interval, actor);
                if (!Bay.HackLocked) ReadyForNextToil();
            };
            hack.WithProgressBar(TargetIndex.A, () => Bay?.HackProgress ?? 0f);
            hack.WithEffect(EffecterDefOf.ConstructMetal, TargetIndex.A);
            hack.FailOnCannotTouch(TargetIndex.A, PathEndMode.InteractionCell);
            hack.defaultCompleteMode = ToilCompleteMode.Never;
            hack.activeSkill = () => SkillDefOf.Crafting;
            hack.handlingFacing = true;
            yield return hack;
        }
    }
}
