using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    #region 思考树节点（未征召时）

    // 有人正走过来登机：站着等
    public class JobGiver_DroneAwaitBoarding : ThinkNode_JobGiver
    {
        public override Job TryGiveJob(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp) || !comp.AwaitingBoarding) return null;
            return JobMaker.MakeJob(RimWorld.JobDefOf.Wait, 60, checkOverrideOnExpiry: true);
        }
    }

    public class JobGiver_DroneReturn : ThinkNode_JobGiver
    {
        public override Job TryGiveJob(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp) || comp.Mode != DroneMode.Return || !comp.HomeValid) return null;
            if (!pawn.CanReach(comp.HomeGantry, PathEndMode.InteractionCell, Danger.Deadly)) return null;
            Job job = JobMaker.MakeJob(JobDefOf.MF_DroneReturn, comp.HomeGantry);
            job.locomotionUrgency = LocomotionUrgency.Sprint;
            return job;
        }
    }

    // 守备：据点半径内；护卫：护卫对象周围。
    // 待命与无处可返时不走动，交给最后的 Wait_Combat 打射程内的敌人。
    public class JobGiver_DroneFight : JobGiver_AIFightEnemy
    {
        private const float EscortFightRadius = 18f;

        public override IntVec3 GetFlagPosition(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp)) return IntVec3.Invalid;
            return comp.Mode == DroneMode.Escort && comp.Escortee != null ? comp.Escortee.PositionHeld : comp.GuardCenter;
        }

        public override float GetFlagRadius(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp)) return 0f;
            return comp.Mode == DroneMode.Escort ? EscortFightRadius : comp.Config.GuardRadius;
        }

        public override Job TryGiveJob(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp) || comp.Mode is DroneMode.Standby or DroneMode.Return) return null;
            return base.TryGiveJob(pawn);
        }

        public override bool TryFindShootingPosition(Pawn pawn, out IntVec3 dest, Verb verbToUse = null)
        {
            dest = IntVec3.Invalid;
            Thing target = pawn.mindState.enemyTarget;
            Verb verb = verbToUse ?? pawn.TryGetAttackVerb(target, true);
            if (verb == null || target == null) return false;
            return CastPositionFinder.TryFindCastPosition(new CastPositionRequest
            {
                caster = pawn,
                target = target,
                verb = verb,
                maxRangeFromTarget = 9999f,
                locus = GetFlagPosition(pawn),
                maxRangeFromLocus = GetFlagRadius(pawn),
                wantCoverFromTarget = verb.EffectiveRange > 7f,
                maxRegions = 50,
            }, out dest);
        }
    }

    // 回到据点或护卫对象旁边
    public class JobGiver_DroneKeepPosition : ThinkNode_JobGiver
    {
        private const float GuardSlack = 4f;
        private const float EscortRadius = 4f;

        public override Job TryGiveJob(Pawn pawn)
        {
            if (!DroneUtility.IsDrone(pawn, out CompExosuitDrone comp)) return null;
            if (comp.Mode == DroneMode.Escort && comp.Escortee is { Spawned: true } escortee)
            {
                if (!pawn.CanReach(escortee, PathEndMode.OnCell, Danger.Deadly)
                    || !JobDriver_FollowClose.FarEnoughAndPossibleToStartJob(pawn, escortee, EscortRadius)) return null;
                Job follow = JobMaker.MakeJob(RimWorld.JobDefOf.FollowClose, escortee);
                follow.expiryInterval = 140;
                follow.checkOverrideOnExpire = true;
                follow.followRadius = EscortRadius;
                return follow;
            }
            if (comp.Mode != DroneMode.Guard || pawn.Position.InHorDistOf(comp.GuardCenter, GuardSlack)) return null;
            IntVec3 dest = RCellFinder.BestOrderedGotoDestNear(comp.GuardCenter, pawn);
            if (!dest.IsValid || dest == pawn.Position || !pawn.CanReach(dest, PathEndMode.OnCell, Danger.Deadly)) return null;
            Job job = JobMaker.MakeJob(RimWorld.JobDefOf.Goto, dest);
            job.locomotionUrgency = LocomotionUrgency.Jog;
            job.expiryInterval = 180;
            job.checkOverrideOnExpire = true;
            return job;
        }
    }

    // 最后一个节点，一定给工作
    public class JobGiver_DroneHold : ThinkNode_JobGiver
    {
        public override Job TryGiveJob(Pawn pawn)
        {
            return JobMaker.MakeJob(RimWorld.JobDefOf.Wait_Combat, 90, checkOverrideOnExpiry: true);
        }
    }

    #endregion

    // 返航对接：走到母港，模块放回假人身上，无人机消失
    public class JobDriver_DroneReturn : JobDriver
    {
        private const int DockTicks = 120;

        private Building_MaintenanceBay Bay => job.GetTarget(TargetIndex.A).Thing as Building_MaintenanceBay;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => Bay != null;

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !DroneUtility.IsDrone(pawn, out CompExosuitDrone comp) || comp.HomeGantry != Bay || !comp.HomeValid);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
            Toil wait = Toils_General.Wait(DockTicks, TargetIndex.A);
            wait.WithProgressBarToilDelay(TargetIndex.A);
            yield return wait;
            Toil dock = ToilMaker.MakeToil("DroneDock");
            dock.initAction = () => Bay.ReceiveDrone(pawn);
            dock.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return dock;
        }
    }

    // 殖民者登上已经出击的无人机
    public class JobDriver_BoardDrone : JobDriver
    {
        private Pawn Drone => job.GetTarget(TargetIndex.A).Thing as Pawn;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return Drone != null && pawn.Reserve(Drone, job, errorOnFailed: errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !DroneUtility.CanBoard(pawn, Drone));
            Toil go = Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            go.AddPreInitAction(() =>
            {
                if (DroneUtility.IsDrone(Drone, out CompExosuitDrone comp)) comp.Notify_BoardingOrdered(pawn);
            });
            yield return go;
            int ticks = MechUtility.GetBoardingTicks(pawn, Drone.TryGetExosuitCore(out Exosuit_Core core) ? core : null, BoardingContext.BoardDrone);
            yield return Toils_General.WaitWith(TargetIndex.A, ticks, true, true).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
            Toil board = ToilMaker.MakeToil("BoardDrone");
            board.initAction = () => DroneUtility.Board(pawn, Drone);
            board.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return board;
        }
    }

    // 下机并交给 AI
    public class JobDriver_HandOverToAI : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => DroneUtility.CanHandOver(pawn);

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => !DroneUtility.CanHandOver(pawn));
            int ticks = MechUtility.GetBoardingTicks(pawn, pawn.TryGetExosuitCore(out Exosuit_Core core) ? core : null, BoardingContext.Field);
            Toil wait = Toils_General.Wait(ticks);
            wait.WithProgressBarToilDelay(TargetIndex.A);
            yield return wait;
            Toil hand = ToilMaker.MakeToil("HandOverToAI");
            hand.initAction = () => DroneUtility.HandOver(pawn);
            hand.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return hand;
        }
    }
}
