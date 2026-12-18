using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 无人驾驶的参数（§6）
    public class CapabilityProps_Unmanned : CapabilityProps
    {
        // 没有燃料电池模块就不能无人出击
        public bool requiresFuel = false;
        // 登上已出击无人机的时间倍率；机体带随地上下机时用那边的倍率
        public float boardingTimeFactor = 2f;
        // 无人机的属性加成（没有技能，射击与近战由种族数值加上这里决定）
        public List<StatModifier> statOffsets;
        // 有人驾驶时 AI 给驾驶员的加成
        public List<StatModifier> pilotedStatOffsets;
        // 两组加成依核心品质缩放
        public bool scaleWithQuality = false;

        public override IEnumerable<string> ConfigErrors(Def parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (boardingTimeFactor <= 0f) yield return $"{parentDef?.defName}: boardingTimeFactor must be greater than 0";
        }
    }

    // 无人驾驶（功能 D）：机体可以在没有驾驶员的情况下出击。和有人驾驶不互斥。
    public class CapabilityWorker_Unmanned : CapabilityWorker
    {
        private static readonly CapabilityProps_Unmanned Defaults = new();

        public static CapabilityProps_Unmanned PropsOf(CapabilitySet set)
        {
            return set != null && set.TryGet(CapabilityDefOf.MF_Cap_Unmanned, out CapabilityProps_Unmanned props) ? props : Defaults;
        }

        public static bool Provides(CapabilitySet set) => set != null && set.Has(CapabilityDefOf.MF_Cap_Unmanned);

        public override float BoardingTimeFactor(Pawn pilot, BoardingContext context, CapabilitySet set)
        {
            // 随地上下机已经给过同样的倍率，不重复计算
            if (context != BoardingContext.BoardDrone || set.Has(CapabilityDefOf.MF_Cap_FieldBoarding)) return 1f;
            return PropsOf(set).boardingTimeFactor;
        }

        // 核心给穿戴者的加成：无人机用 statOffsets，驾驶员用 pilotedStatOffsets
        public static float StatOffset(Exosuit_Core core, StatDef stat)
        {
            CapabilitySet set = core.Capabilities;
            if (!Provides(set)) return 0f;
            Pawn wearer = core.Wearer;
            if (wearer == null) return 0f;
            bool drone = DroneUtility.IsDrone(wearer);
            float total = 0f;
            foreach (CapabilityProps p in set.PropsFor(CapabilityDefOf.MF_Cap_Unmanned))
            {
                if (p is not CapabilityProps_Unmanned props) continue;
                List<StatModifier> list = drone ? props.statOffsets : props.pilotedStatOffsets;
                if (list == null) continue;
                float offset = list.GetStatOffsetFromList(stat);
                if (offset != 0f && props.scaleWithQuality && core.TryGetQuality(out QualityCategory quality))
                {
                    offset *= MechUtility.qualityToHPFactor[quality];
                }
                total += offset;
            }
            return total;
        }

        public override IEnumerable<Gizmo> GetPilotGizmos(Pawn pilot, Exosuit_Core core, CapabilitySet set)
        {
            if (pilot == null || !pilot.Spawned || !pilot.IsColonistPlayerControlled) yield break;
            // 下机并交给 AI 是野外下机的另一种方式，所以机体要能在野外下机
            if (!set.Has(CapabilityDefOf.MF_Cap_FieldBoarding) || set.Has(CapabilityDefOf.MF_Cap_PermanentLink)) yield break;

            Command_Action command = new()
            {
                defaultLabel = "MF_HandOverToAI".Translate(),
                defaultDesc = "MF_HandOverToAI_Desc".Translate(),
                icon = Resources.GetOutIcon,
                action = () => MechUtility.ConfirmGearOffThen(pilot, () => DroneUtility.OrderHandOver(pilot)),
            };
            AcceptanceReport report = DroneUtility.CanHandOver(pilot);
            if (!report) command.Disable(report.Reason);
            yield return command;
        }

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats(CapabilitySet set)
        {
            foreach (CapabilityProps p in set.PropsFor(def))
            {
                if (p is not CapabilityProps_Unmanned props) continue;
                if (props.requiresFuel)
                {
                    yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "MF_Unmanned_Stat_Fuel".Translate(), "Yes".Translate(),
                        "MF_Unmanned_Stat_Fuel_Desc".Translate(), 4980);
                }
                foreach (StatDrawEntry e in OffsetEntries(props.statOffsets, "MF_Unmanned_Stat_Offset", 4979)) yield return e;
                foreach (StatDrawEntry e in OffsetEntries(props.pilotedStatOffsets, "MF_Unmanned_Stat_PilotedOffset", 4978)) yield return e;
            }
        }

        private static IEnumerable<StatDrawEntry> OffsetEntries(List<StatModifier> list, string key, int order)
        {
            if (list == null) yield break;
            foreach (StatModifier m in list)
            {
                yield return new StatDrawEntry(StatCategoryDefOf.Apparel, key.Translate(m.stat.LabelCap),
                    m.stat.ValueToString(m.value, ToStringNumberSense.Offset), m.stat.description, order);
            }
        }
    }
}
