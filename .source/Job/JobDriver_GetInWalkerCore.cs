using RimWorld;
using RimWorld.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Verse;
using Verse.AI;

namespace Exosuit
{
    public class JobDriver_GetInWalkerCore_Drafted : JobDriver_GetInWalkerCore
    {
        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(maintenanceBay);

            yield return Toils_Goto.GotoThing(maintenanceBay, PathEndMode.InteractionCell);
            yield return Toils_General.WaitWith(TargetIndex.A, Wait, true, true);
            Toil gearUp = new()
            {
                initAction = () =>
                {
                    if (pawn.CurJob.GetTarget(TargetIndex.A).Thing is Building_MaintenanceBay bay)
                    {
                        pawn.Position = bay.Position;
                        bay.GearUp(pawn);
                        pawn.drafter.Drafted = true;
                    }
                }
            };
            yield return gearUp;
        }
    }
    public class JobDriver_GetInWalkerCore : JobDriver
    {
        protected const TargetIndex maintenanceBay = TargetIndex.A;
        protected Building_MaintenanceBay Bay => this.job.GetTarget(maintenanceBay).Thing as Building_MaintenanceBay;
        protected int Wait => MechUtility.GetBoardingTicks(pawn, Bay?.Core, Bay?.BoardingContextHere ?? BoardingContext.Gantry, Bay);
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (Bay != null && Bay.HasGearCore && MechUtility.CanGearUpCapabilities(pawn, Bay) is { Accepted: false } capabilityReport)
            {
                Messages.Message(capabilityReport.Reason, pawn, MessageTypeDefOf.RejectInput, false);
                return false;
            }

            if (!Bay.CanGear(pawn,out _))
            {
                Messages.Message("WG_ApparelLayerTaken".Translate(GetActor().Name.ToString()), MessageTypeDefOf.RejectInput, false);
                return false;
            }
            if (!Bay.HasGearCore)
            {
                Log.Error("Bay have no Gear but chosen as target!");
                return false;
            }
            AcceptanceReport wearReport = Bay.CanWearAllModules(pawn);
            if (!wearReport)
            {
                Messages.Message(wearReport.Reason, pawn, MessageTypeDefOf.RejectInput, false);
                return false;
            }

            AcceptanceReport pilotReport = MechUtility.MeetsPilotRequirements(pawn, Bay.Core);
            if (!pilotReport)
            {
                Messages.Message(pilotReport.Reason, MessageTypeDefOf.RejectInput, false);
                return false;
            }

            return this.pawn.Reserve(this.job.GetTarget(maintenanceBay), this.job, errorOnFailed: errorOnFailed);
        }
        public override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(maintenanceBay);

            yield return Toils_Goto.GotoThing(maintenanceBay, PathEndMode.InteractionCell);
            yield return Toils_General.WaitWith(TargetIndex.A, Wait, true, true);
            Toil gearUp = new()
            {
                initAction = () =>
                {
                    Pawn actor = this.pawn;
                    if (actor.CurJob.GetTarget(TargetIndex.A).Thing is Building_MaintenanceBay bay)
                    {
                        actor.Position = bay.Position;
                        bay.GearUp(actor);
                        actor.drafter.Drafted = false;
                    }
                }
            };
            yield return gearUp;
        }
    }
}