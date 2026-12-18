using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 原地下机（§3）：等待登机时间后，把机体停成野外停机体
    public class JobDriver_GetOffInField : JobDriver
    {
        private int Wait => MechUtility.GetBoardingTicks(pawn, pawn.TryGetExosuitCore(out Exosuit_Core core) ? core : null, BoardingContext.Field);

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            AcceptanceReport report = FieldDockUtility.CanDismount(pawn);
            if (!report && errorOnFailed && !report.Reason.NullOrEmpty())
            {
                Messages.Message(report.Reason, pawn, MessageTypeDefOf.RejectInput, false);
            }
            return report;
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() => !pawn.CanGearOff());
            Toil wait = Toils_General.Wait(Wait);
            wait.WithProgressBarToilDelay(TargetIndex.A);
            yield return wait;

            Toil dismount = ToilMaker.MakeToil("FieldDismount");
            dismount.initAction = () =>
            {
                // 等待期间空地可能被占用
                if (FieldDockUtility.Dismount(pawn) == null && pawn.Faction == Faction.OfPlayer)
                {
                    Messages.Message("MF_FieldDismount_NoSpace".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                }
            };
            dismount.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return dismount;
        }
    }

    // 突袭者：附近有没人看守的停放机体时，登上去开走（§3）。插在 AssaultColony 的交战节点之前。
    public class JobGiver_StealParkedExosuit : ThinkNode_JobGiver
    {
        public override Job TryGiveJob(Pawn pawn)
        {
            ExosuitSettings settings = ExosuitSettings.Instance;
            if (settings.fieldSeizeChance <= 0f || pawn.Map == null) return null;
            List<Thing> docks = pawn.Map.listerThings.ThingsOfDef(ThingDefOf.MF_Building_FieldDock);
            if (docks.Count == 0 || pawn.Faction == null || pawn.Faction == Faction.OfPlayer) return null;

            Building_FieldDock best = null;
            float bestDist = settings.fieldSeizeDistance * settings.fieldSeizeDistance;
            foreach (Thing t in docks)
            {
                if (t is not Building_FieldDock dock) continue;
                float dist = dock.Position.DistanceToSquared(pawn.Position);
                if (dist > bestDist) continue;
                // 每个敌人对每台机体只掷一次，不会因为一直重算而必定触发
                if (!Rand.ChanceSeeded(settings.fieldSeizeChance, Gen.HashCombineInt(pawn.thingIDNumber, dock.thingIDNumber))) continue;
                if (!dock.CanBeSeizedBy(pawn) || dock.IsGuarded) continue;
                if (!pawn.CanReserveAndReach(dock, PathEndMode.InteractionCell, Danger.Deadly)) continue;
                best = dock;
                bestDist = dist;
            }
            if (best == null) return null;
            Job job = JobMaker.MakeJob(JobDefOf.WG_SeizeFieldDock, best);
            job.locomotionUrgency = LocomotionUrgency.Sprint;
            return job;
        }
    }

    public class JobDriver_SeizeFieldDock : JobDriver
    {
        private Building_FieldDock Dock => job.GetTarget(TargetIndex.A).Thing as Building_FieldDock;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return Dock != null && pawn.Reserve(Dock, job, errorOnFailed: errorOnFailed);
        }

        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            // 有人回来看守就放弃，转回交战
            this.FailOn(() => Dock.IsGuarded || !Dock.CanBeSeizedBy(pawn));

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);

            Toil hack = ToilMaker.MakeToil("HackFieldDockLock");
            hack.initAction = () =>
            {
                pawn.pather.StopDead();
                if (Dock.Faction == Faction.OfPlayer)
                {
                    Messages.Message((Dock.Locked ? "MF_FieldDock_BeingHacked" : "MF_FieldDock_BeingSeized").Translate(pawn.LabelShort, Dock.Label), Dock, MessageTypeDefOf.ThreatSmall);
                }
                if (!Dock.Locked) ReadyForNextToil();
            };
            hack.tickIntervalAction = delta =>
            {
                Dock.AddLockHackWork(delta, pawn);
                if (!Dock.Locked) ReadyForNextToil();
            };
            hack.defaultCompleteMode = ToilCompleteMode.Never;
            hack.WithProgressBar(TargetIndex.A, () => Dock.LockHackProgress(pawn));
            yield return hack;

            // 途中又被上锁就从头来过
            Toil board = Toils_General.WaitWith(TargetIndex.A, MechUtility.GetBoardingTicks(pawn, Dock.Core, BoardingContext.Field, Dock), true, true);
            board.FailOn(() => Dock.Locked);
            yield return board;

            Toil take = ToilMaker.MakeToil("SeizeFieldDock");
            take.initAction = () => Dock.SeizedBy(pawn);
            take.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return take;
        }
    }
}
