using System.Collections.Generic;
using System.Linq;
using System.Text;
using Multiplayer.API;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 协助登机（§5.2）：把无法行动的驾驶员送上架上的机体。
    public partial class Building_MaintenanceBay
    {
        // 自动：搬运者和医生会主动去接指派给这座整备架的驾驶员
        private bool autoAssistBoarding;
        // 不允许自动登机的机体（永久锁定）：玩家确认过的驾驶员。换人就要重新确认
        private Pawn assistConfirmedPilot;
        // 这次登机是别人送上来的
        private bool assistedGearUp;

        public Pawn AssignedPilot => GetComp<CompAssignableToPawn_Parking>()?.AssignedPawnsForReading.FirstOrDefault();

        public bool OffersAssistedBoarding => Spawned && Faction == Faction.OfPlayer && HasGearCore && Ext.CanAssistBoarding
            && CapabilityWorker_MobilityAssist.Provides(PreviewCapabilities);

        // 缺肢的人能不能穿这台机体
        private bool AllowsMissingParts => CapabilityWorker_MobilityAssist.Provides(PreviewCapabilities);

        // requireNeed：开始搬运时驾驶员必须真的动不了；搬到一半自己能动了仍然可以完成登机
        public AcceptanceReport CanAssistBoard(Pawn pilot, bool requireNeed = true)
        {
            if (pilot == null || pilot.Dead || pilot.MapHeld != Map || pilot.Faction != Faction.OfPlayer) return false;
            if (!Ext.CanAssistBoarding) return "MF_Assist_BayNotSupported".Translate();
            if (HasGearCore && !CapabilityWorker_MobilityAssist.Provides(PreviewCapabilities)) return "MF_Assist_FrameNotSupported".Translate();
            AcceptanceReport accept = CanAcceptPawn(pilot);
            if (!accept) return accept;
            if (requireNeed && !AssistedBoardingUtility.NeedsAssist(pilot)) return "MF_Assist_NotNeeded".Translate(pilot.LabelShort);
            if (pilot.InMentalState) return "MF_Assist_MentalState".Translate(pilot.LabelShort);
            if (!CanGear(pilot, out _)) return "WG_ApparelLayerTaken".Translate(pilot.LabelShort);
            AcceptanceReport requirements = MechUtility.MeetsPilotRequirements(pilot, Core);
            if (!requirements) return requirements;
            return AssistedBoardingUtility.CanStandInFrame(pilot, this);
        }

        // 自动协助登机是否对这位驾驶员有效
        public bool AutoAssistActiveFor(Pawn pilot)
        {
            return autoAssistBoarding && (pilot == null || assistConfirmedPilot == pilot || MechUtility.AllowsAutoBoarding(pilot, this));
        }

        // 工作系统现在可以去接的驾驶员
        public Pawn PilotToFetch
        {
            get
            {
                if (!autoAssistBoarding || !OffersAssistedBoarding) return null;
                Pawn pilot = AssignedPilot;
                if (pilot == null || !pilot.Spawned || !AssistedBoardingUtility.NeedsAssist(pilot) || !AutoAssistActiveFor(pilot)) return null;
                return !AssistedBoardingUtility.StillRecovering(pilot) && CanAssistBoard(pilot) ? pilot : null;
            }
        }

        [SyncMethod]
        public void SetAutoAssist(bool value, Pawn confirmedPilot)
        {
            autoAssistBoarding = value;
            assistConfirmedPilot = value ? confirmedPilot : null;
        }

        // 立即送上机：挑一个人马上去做；回传执行者
        [SyncMethod]
        public void OrderAssistNow(Pawn pilot)
        {
            if (!CanAssistBoard(pilot)) return;
            Pawn carrier = AssistedBoardingUtility.FindCarrier(pilot, this);
            if (carrier == null)
            {
                Messages.Message("MF_Assist_NoCarrier".Translate(pilot.LabelShort), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (carrier.Drafted) carrier.drafter.Drafted = false;
            carrier.jobs.TryTakeOrderedJob(AssistedBoardingUtility.MakeCarryJob(pilot, this), JobTag.Misc);
        }

        // 由搬运者装上机体
        public void GearUpAssisted(Pawn pilot)
        {
            assistedGearUp = true;
            try
            {
                GearUp(pilot);
            }
            finally
            {
                assistedGearUp = false;
            }
        }

        // 确认只对一次登机有效：强制分离之后不会马上又被送回永久锁定的机体
        private void Notify_AssistGearedUp()
        {
            assistConfirmedPilot = null;
        }

        // 站着的驾驶员依命令下机后倒地：这是玩家的决定，关掉自动，免得马上又被送回去
        private void Notify_AssistGearedDown(Pawn pilot, bool wasStanding)
        {
            if (!wasStanding || !pilot.Downed) return;
            autoAssistBoarding = false;
            assistConfirmedPilot = null;
        }

        public IEnumerable<Gizmo> GetAssistGizmos()
        {
            if (!OffersAssistedBoarding) yield break;
            Pawn pilot = AssignedPilot;

            yield return new Command_Toggle
            {
                defaultLabel = "MF_AssistBoarding".Translate(),
                defaultDesc = "MF_AssistBoarding_Desc".Translate(),
                icon = Resources.WG_GetInWalker,
                isActive = () => AutoAssistActiveFor(AssignedPilot),
                toggleAction = () =>
                {
                    Pawn assigned = AssignedPilot;
                    if (AutoAssistActiveFor(assigned))
                    {
                        SetAutoAssist(false, null);
                        return;
                    }
                    // 永久锁定的机体不会自动登机，所以要玩家对这位驾驶员明确同意
                    if (assigned != null && !MechUtility.AllowsAutoBoarding(assigned, this))
                    {
                        MechUtility.ConfirmBoardingThen(assigned, this, () => SetAutoAssist(true, assigned));
                        return;
                    }
                    SetAutoAssist(true, null);
                },
            };

            if (pilot == null || !AssistedBoardingUtility.NeedsAssist(pilot)) yield break;
            Command_Action now = new()
            {
                defaultLabel = "MF_AssistBoardingNow".Translate(),
                defaultDesc = "MF_AssistBoardingNow_Desc".Translate(pilot.LabelShort),
                icon = Resources.WG_GetInWalker,
                action = () => MechUtility.ConfirmBoardingThen(pilot, this, () => OrderAssistNow(pilot)),
            };
            AcceptanceReport report = CanAssistBoard(pilot);
            if (!report) now.Disable(report.Reason);
            yield return now;
        }

        // 开着自动时说明现在在等什么
        private void AppendAssistInspect(StringBuilder sb)
        {
            if (!autoAssistBoarding || !OffersAssistedBoarding) return;
            Pawn pilot = AssignedPilot;
            string text;
            if (pilot == null)
            {
                text = "MF_Assist_NoPilot".Translate();
            }
            else if (!AssistedBoardingUtility.NeedsAssist(pilot) || !AutoAssistActiveFor(pilot))
            {
                return;
            }
            else
            {
                AcceptanceReport report = CanAssistBoard(pilot);
                text = !report ? report.Reason
                    : AssistedBoardingUtility.StillRecovering(pilot) ? "MF_Assist_Recovering".Translate(pilot.LabelShort)
                    : "MF_Assist_Waiting".Translate(pilot.LabelShort);
            }
            if (text.NullOrEmpty()) return;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append("MF_AssistBoarding".Translate() + ": " + text);
        }

        private void ExposeAssist()
        {
            Scribe_Values.Look(ref autoAssistBoarding, "autoAssistBoarding", false);
            Scribe_References.Look(ref assistConfirmedPilot, "assistConfirmedPilot");
        }
    }
}
