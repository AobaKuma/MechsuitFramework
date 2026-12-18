using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 协助登机（§5.2）：谁需要协助、机体能不能让他站起来、谁能搬
    public static class AssistedBoardingUtility
    {
        public static bool NeedsAssist(Pawn pilot)
        {
            return pilot?.health != null && !pilot.Dead && (pilot.Downed || !pilot.health.capacities.CapableOf(PawnCapacityDefOf.Moving));
        }

        // 还在治疗或养病：自动搬运会等他们好，玩家直接下令时不限制
        public static bool StillRecovering(Pawn pilot)
        {
            return HealthAIUtility.ShouldBeTendedNowByPlayer(pilot)
                || HealthAIUtility.ShouldHaveSurgeryDoneNow(pilot)
                || pilot.health.hediffSet.HasTendedAndHealingInjury()
                || pilot.health.hediffSet.HasImmunizableNotImmuneHediff();
        }

        // 装上机体后能不能站起来：昏迷、疼痛休克的人装上去还是倒地，没有意义
        public static AcceptanceReport CanStandInFrame(Pawn pilot, Building_MaintenanceBay bay)
        {
            if (pilot.ageTracker.CurLifeStage.alwaysDowned) return false;
            if (!pilot.health.capacities.CanBeAwake) return "MF_Assist_Unconscious".Translate(pilot.LabelShort);
            if (!pilot.kindDef.ignoresPainShock)
            {
                // 模块可以用 equippedStatOffsets 提高疼痛休克的门槛
                float threshold = pilot.GetStatValue(StatDefOf.PainShockThreshold)
                    + bay.DummyModules.Sum(a => StatWorker.StatOffsetFromGear(a, StatDefOf.PainShockThreshold));
                if (pilot.health.hediffSet.PainTotal >= threshold) return "MF_Assist_InPain".Translate(pilot.LabelShort);
            }
            PawnCapacityDef moving = PawnCapacityDefOf.Moving;
            float level = UnityEngine.Mathf.Max(pilot.health.capacities.GetLevel(moving), CapabilityWorker_MobilityAssist.FloorFor(bay.PreviewCapabilities, moving));
            if (level <= moving.minForCapable) return "MF_Assist_FrameNotSupported".Translate();
            return true;
        }

        public static bool CanCarry(Pawn carrier, Pawn pilot, Building_MaintenanceBay bay, bool forced = false)
        {
            if (carrier == null || carrier == pilot || !carrier.Spawned || carrier.Downed || carrier.InMentalState) return false;
            if (!carrier.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return false;
            if (carrier.carryTracker == null || carrier.carryTracker.MaxStackSpaceEver(pilot.def) < 1) return false;
            return carrier.CanReserveAndReach(pilot, PathEndMode.ClosestTouch, Danger.Deadly, ignoreOtherReservations: forced)
                && carrier.CanReserveAndReach(bay, PathEndMode.InteractionCell, Danger.Deadly, ignoreOtherReservations: forced);
        }

        // 「立即送上机」：自动挑最近、手上没有要紧事的人
        public static Pawn FindCarrier(Pawn pilot, Building_MaintenanceBay bay)
        {
            return bay.Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)
                .Where(p => (p.IsColonistPlayerControlled || p.IsColonyMechPlayerControlled) && DoesCarryingWork(p) && CanCarry(p, pilot, bay))
                .OrderBy(p => p.Drafted ? 2 : p.CurJob?.playerForced == true ? 1 : 0)
                .ThenBy(p => p.Position.DistanceToSquared(pilot.Position))
                .ThenBy(p => p.thingIDNumber)
                .FirstOrDefault();
        }

        private static bool DoesCarryingWork(Pawn p)
        {
            return !p.WorkTypeIsDisabled(WorkTypeDefOf.Hauling) || !p.WorkTypeIsDisabled(WorkTypeDefOf.Doctor);
        }

        // 右键选单用：指派给他的整备架优先，其次最近的、没有指派给别人的。
        // 没有一座能用时，report 是第一座不能用的原因；地图上没有这种机体时回传 null 且没有原因。
        public static Building_MaintenanceBay FindBayFor(Pawn pilot, Pawn carrier, out AcceptanceReport report)
        {
            report = false;
            Building_MaintenanceBay best = null;
            float bestScore = float.MaxValue;
            foreach (Building_MaintenanceBay bay in pilot.Map.GetMapBays())
            {
                if (!bay.OffersAssistedBoarding) continue;
                bool assigned = bay.AssignedPilot == pilot;
                if (!assigned && bay.AssignedPilot != null) continue;
                AcceptanceReport r = bay.CanAssistBoard(pilot);
                if (r && !CanCarry(carrier, pilot, bay, forced: true)) r = "NoPath".Translate().CapitalizeFirst();
                if (!r)
                {
                    if (report.Reason.NullOrEmpty() || assigned) report = r;
                    continue;
                }
                float score = bay.Position.DistanceToSquared(pilot.Position) + (assigned ? 0f : 1e8f);
                if (score >= bestScore) continue;
                best = bay;
                bestScore = score;
            }
            if (best != null) report = true;
            return best;
        }

        public static Job MakeCarryJob(Pawn pilot, Building_MaintenanceBay bay)
        {
            Job job = JobMaker.MakeJob(JobDefOf.WG_CarryPilotToGantry, bay, pilot);
            job.count = 1;
            return job;
        }

        // 离开机体后倒地的驾驶员：让刚处理完的人接着送他上床
        public static bool TryQueueRescue(Pawn rescuer, Pawn patient)
        {
            if (rescuer?.jobs == null || patient == null || !patient.Spawned || patient.PawnWearingExosuitCore()) return false;
            if (!HealthAIUtility.CanRescueNow(rescuer, patient, forced: true)) return false;
            Building_Bed bed = RestUtility.FindBedFor(patient, rescuer, checkSocialProperness: false);
            if (bed == null) return false;
            Job job = JobMaker.MakeJob(RimWorld.JobDefOf.Rescue, patient, bed);
            job.count = 1;
            rescuer.jobs.jobQueue.EnqueueFirst(job);
            return true;
        }
    }
}
