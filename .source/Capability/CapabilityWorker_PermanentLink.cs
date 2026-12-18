using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 永久锁定的参数（§4）。数值是暂定值，内容模组可以全部覆写。
    public class CapabilityProps_PermanentLink : CapabilityProps
    {
        // false = 至死方休：对接时也不能强制分离
        public bool allowForcedSeparation = true;
        public float separationWork = 3000f;

        // 以执行者的医疗等级为横轴；失败机率另外除以龙门架的工作速度
        public SimpleCurve failureChanceByMedicine = new()
        {
            new CurvePoint(0f, 0.5f),
            new CurvePoint(8f, 0.15f),
            new CurvePoint(20f, 0.02f),
        };
        public SimpleCurve traumaSeverityByMedicine = new()
        {
            new CurvePoint(0f, 0.9f),
            new CurvePoint(8f, 0.6f),
            new CurvePoint(20f, 0.3f),
        };

        // 失败时驾驶员受到的总伤害
        public FloatRange failureDamage = new(6f, 14f);

        public HediffDef traumaHediff = null;   // 没填时用 MF_SeparationTrauma
        public ThoughtDef separatedThought = null;  // 没填时用 MF_SeparatedFromFrame

        public float FailureChance(int medicine, float workSpeed)
        {
            return Mathf.Clamp01(failureChanceByMedicine.Evaluate(medicine) / Mathf.Max(workSpeed, 0.1f));
        }

        public float TraumaSeverity(int medicine) => Mathf.Clamp01(traumaSeverityByMedicine.Evaluate(medicine));

        public override IEnumerable<string> ConfigErrors(Def parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (separationWork <= 0f) yield return $"{parentDef?.defName}: separationWork must be greater than 0";
            if (failureChanceByMedicine == null || traumaSeverityByMedicine == null)
            {
                yield return $"{parentDef?.defName}: permanent link curves must not be null";
            }
        }
    }

    // 永久锁定（功能 B）：挡下所有下机入口、禁止自动登机、手动登机前确认。
    // 只有对接时的强制分离、机体被击毁或驾驶员死亡能让人离开机体。
    public class CapabilityWorker_PermanentLink : CapabilityWorker
    {
        private static readonly CapabilityProps_PermanentLink Defaults = new();

        // XML 没指定参数类别时用默认值；多个来源时取第一个
        public static CapabilityProps_PermanentLink PropsOf(CapabilitySet set)
        {
            return set != null && set.TryGet(CapabilityDefOf.MF_Cap_PermanentLink, out CapabilityProps_PermanentLink props) ? props : Defaults;
        }

        public static bool AllowsForcedSeparation(CapabilitySet set)
        {
            return set.PropsFor(CapabilityDefOf.MF_Cap_PermanentLink).All(p => p is not CapabilityProps_PermanentLink link || link.allowForcedSeparation);
        }

        public override AcceptanceReport CanGearDown(Pawn pilot, CapabilitySet set)
        {
            return "MF_Cap_PermanentLink_CannotGearOff".Translate(pilot.LabelShort);
        }

        public override bool AllowsEject(Pawn pilot, EjectReason reason, CapabilitySet set)
        {
            if (reason == EjectReason.Destroyed) return true;
            return reason == EjectReason.ForcedSeparation && AllowsForcedSeparation(set);
        }

        public override bool AllowsAutoBoarding(Pawn pilot, CapabilitySet set) => false;

        public override string BoardingConfirmationText(Pawn pilot, CapabilitySet set)
        {
            string key = AllowsForcedSeparation(set) ? "MF_Cap_PermanentLink_Confirm" : "MF_Cap_PermanentLink_ConfirmForever";
            return key.Translate(pilot.LabelShort);
        }

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats(CapabilitySet set)
        {
            bool allowed = AllowsForcedSeparation(set);
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "MF_ForcedSeparation".Translate(),
                (allowed ? "Yes" : "No").Translate(), "MF_ForcedSeparation_StatDesc".Translate(), 4980);
        }
    }
}
