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
    // 强制分离（§4）：永久锁定的驾驶员只能在对接时由医生从机体里拆出来。
    public partial class Building_MaintenanceBay
    {
        private Pawn separationPilot;
        private float separationWorkDone;

        // 等待强制分离的驾驶员；离开对接就视为取消
        public Pawn SeparationPilot => separationPilot != null && separationPilot == DockedPilot ? separationPilot : null;

        public float SeparationWorkTotal => SeparationPropsOf(separationPilot).separationWork;

        public float SeparationProgress => separationPilot == null ? 0f : Mathf.Clamp01(separationWorkDone / SeparationWorkTotal);

        private static CapabilityProps_PermanentLink SeparationPropsOf(Pawn pilot) => CapabilityWorker_PermanentLink.PropsOf(pilot.Capabilities());

        public AcceptanceReport CanForceSeparate(Pawn pilot)
        {
            if (pilot == null || DockedPilot != pilot) return "MF_Separation_NotDocked".Translate();
            if (!pilot.HasCapability(CapabilityDefOf.MF_Cap_PermanentLink)) return false;
            if (!Ext.CanForceSeparate) return "MF_Separation_NotSupported".Translate();
            if (!CapabilityWorker_PermanentLink.AllowsForcedSeparation(pilot.Capabilities())) return "MF_Separation_Forbidden".Translate();
            return true;
        }

        // 失败机率：执行者的医疗等级 + 龙门架工作速度
        public float SeparationFailureChance(Pawn pilot, Pawn doctor)
        {
            int medicine = doctor?.skills?.GetSkill(SkillDefOf.Medicine).Level ?? 0;
            return SeparationPropsOf(pilot).FailureChance(medicine, this.GetStatValue(StatDefOf.WorkTableWorkSpeedFactor));
        }

        [SyncMethod]
        public void RequestForcedSeparation()
        {
            Pawn pilot = DockedPilot;
            if (!CanForceSeparate(pilot)) return;
            if (separationPilot != pilot) separationWorkDone = 0f;
            separationPilot = pilot;
        }

        [SyncMethod]
        public void CancelForcedSeparation()
        {
            separationPilot = null;
            separationWorkDone = 0f;
        }

        public void AddSeparationWork(float amount, Pawn doctor)
        {
            if (SeparationPilot == null) return;
            separationWorkDone += amount;
            if (separationWorkDone >= SeparationWorkTotal)
            {
                CompleteForcedSeparation(doctor);
            }
        }

        // 工作完成：掷失败机率。成功时模块留在架上，驾驶员带着后遗症离开；失败时驾驶员受伤，需要重新下令。
        public bool CompleteForcedSeparation(Pawn doctor)
        {
            Pawn pilot = SeparationPilot;
            CancelForcedSeparation();
            if (!CanForceSeparate(pilot)) return false;

            CapabilityProps_PermanentLink props = SeparationPropsOf(pilot);
            if (Rand.Chance(SeparationFailureChance(pilot, doctor)))
            {
                HurtPilotInFrame(pilot, props.failureDamage.RandomInRange, doctor);
                Messages.Message("MF_Separation_Failed".Translate(doctor?.LabelShort ?? "", pilot.LabelShort), pilot, MessageTypeDefOf.NegativeEvent);
                return false;
            }

            bool ejected = MechUtility.EjectPilot(pilot, EjectReason.ForcedSeparation, a =>
            {
                if (TryPutOnDummy(a) && a is Exosuit_Core core) Core = core;
            });
            if (!ejected) return false;

            CancelDockedWork(null);
            dockedPilot = null;
            TryUpdateCache(true);
            if (pilot.CurJobDef == JobDefOf.WG_DockAtGantry) pilot.jobs.EndCurrentJob(JobCondition.InterruptForced);

            int medicine = doctor?.skills?.GetSkill(SkillDefOf.Medicine).Level ?? 0;
            HediffDef trauma = props.traumaHediff ?? MiscDefOf.MF_SeparationTrauma;
            if (trauma != null && !pilot.Dead)
            {
                // 新加上的直接用算出的严重度；还没好的旧创伤只会加重，不会变轻
                Hediff existing = pilot.health.hediffSet.GetFirstHediffOfDef(trauma);
                float severity = Mathf.Max(existing?.Severity ?? 0f, props.TraumaSeverity(medicine));
                (existing ?? pilot.health.AddHediff(trauma)).Severity = severity;
            }
            ThoughtDef thought = props.separatedThought ?? ThoughtDefOf.MF_SeparatedFromFrame;
            if (thought != null) pilot.needs?.mood?.thoughts?.memories?.TryGainMemory(thought);

            Messages.Message("MF_Separation_Done".Translate(doctor?.LabelShort ?? "", pilot.LabelShort), pilot, MessageTypeDefOf.PositiveEvent);
            return true;
        }

        // 直接伤到机体里的人：不经过机体的结构值与护甲
        private static void HurtPilotInFrame(Pawn pilot, float total, Pawn instigator)
        {
            bool previous = ExosuitArmorModel.passingThroughToPilot;
            ExosuitArmorModel.passingThroughToPilot = true;
            try
            {
                while (total > 0f && !pilot.Dead)
                {
                    float amount = Mathf.Min(total, Rand.Range(3f, 7f));
                    total -= amount;
                    DamageInfo dinfo = new(DamageDefOf.SurgicalCut, amount, 999f, -1f, instigator);
                    dinfo.SetIgnoreArmor(true);
                    pilot.TakeDamage(dinfo);
                }
            }
            finally
            {
                ExosuitArmorModel.passingThroughToPilot = previous;
            }
        }

        private IEnumerable<Gizmo> GetSeparationGizmos()
        {
            Pawn pilot = DockedPilot;
            if (pilot == null || !Faction.IsPlayer || !pilot.HasCapability(CapabilityDefOf.MF_Cap_PermanentLink)) yield break;

            if (SeparationPilot != null)
            {
                yield return new Command_Action
                {
                    defaultLabel = "MF_Separation_Cancel".Translate(),
                    defaultDesc = "MF_Separation_Cancel_Desc".Translate(pilot.LabelShort),
                    icon = TexCommand.ClearPrioritizedWork,
                    action = CancelForcedSeparation,
                };
                yield break;
            }

            Command_Action separate = new()
            {
                defaultLabel = "MF_ForcedSeparation".Translate(),
                defaultDesc = "MF_ForcedSeparation_Desc".Translate(pilot.LabelShort),
                icon = Resources.catapultEject,
                action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    SeparationConfirmText(pilot), RequestForcedSeparation, destructive: true)),
            };
            AcceptanceReport report = CanForceSeparate(pilot);
            if (!report) separate.Disable(report.Reason);
            yield return separate;
        }

        private string SeparationConfirmText(Pawn pilot)
        {
            Pawn best = Map.mapPawns.FreeColonistsSpawned
                .Where(p => p != pilot && !p.Downed && !p.WorkTypeIsDisabled(WorkTypeDefOf.Doctor))
                .MaxByWithFallback(p => p.skills?.GetSkill(SkillDefOf.Medicine).Level ?? 0);
            TaggedString text = "MF_ForcedSeparation_Confirm".Translate(pilot.LabelShort);
            text += "\n\n" + (best == null
                ? "MF_ForcedSeparation_NoDoctor".Translate()
                : "MF_ForcedSeparation_Chance".Translate(best.LabelShort, SeparationFailureChance(pilot, best).ToStringPercent()));
            return text;
        }

        private void AppendSeparationInspect(StringBuilder sb)
        {
            if (SeparationPilot == null) return;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append("MF_Separation_Pending".Translate(SeparationProgress.ToStringPercent()));
        }

        private void ExposeSeparation()
        {
            Pawn saved = Scribe.mode == LoadSaveMode.Saving ? SeparationPilot : separationPilot;
            Scribe_References.Look(ref saved, "separationPilot");
            if (Scribe.mode != LoadSaveMode.Saving) separationPilot = saved;
            Scribe_Values.Look(ref separationWorkDone, "separationWorkDone", 0f);
        }
    }
}
