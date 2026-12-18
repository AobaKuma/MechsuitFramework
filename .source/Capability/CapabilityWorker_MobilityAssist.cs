using System.Collections.Generic;
using System.Linq;
using System.Xml;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 一项能力的下限。XML 写法：<Moving>0.6</Moving>
    public class CapacityFloor
    {
        public PawnCapacityDef capacity;
        public float level;

        public void LoadDataFromXmlCustom(XmlNode xmlRoot)
        {
            DirectXmlCrossRefLoader.RegisterObjectWantsCrossRef(this, nameof(capacity), xmlRoot.Name);
            level = ParseHelper.FromString<float>(xmlRoot.FirstChild.Value);
        }
    }

    // 行动辅助的参数（§5）
    public class CapabilityProps_MobilityAssist : CapabilityProps
    {
        public const float DefaultMovingFloor = 0.6f;
        public const float DefaultManipulationFloor = 0.5f;

        // 没填时：移动 0.6、操作 0.5
        public List<CapacityFloor> capacityFloors;

        // 由别人送上机的时间倍率（要固定驾驶员，所以较慢）
        public float assistedBoardingFactor = 1.5f;

        // 机体只能代劳「昏迷时归零」的能力（移动、操作等）；意识、呼吸这类维生能力不能设下限
        public static bool CanHaveFloor(PawnCapacityDef capacity) => capacity != null && capacity.zeroIfCannotBeAwake;

        public float FloorFor(PawnCapacityDef capacity)
        {
            if (!CanHaveFloor(capacity)) return 0f;
            if (capacityFloors == null)
            {
                if (capacity == PawnCapacityDefOf.Moving) return DefaultMovingFloor;
                return capacity == PawnCapacityDefOf.Manipulation ? DefaultManipulationFloor : 0f;
            }
            float best = 0f;
            foreach (CapacityFloor f in capacityFloors)
            {
                if (f.capacity == capacity && f.level > best) best = f.level;
            }
            return best;
        }

        public override IEnumerable<string> ConfigErrors(Def parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            if (assistedBoardingFactor <= 0f) yield return $"{parentDef?.defName}: assistedBoardingFactor must be greater than 0";
            if (capacityFloors == null) yield break;
            foreach (CapacityFloor f in capacityFloors)
            {
                if (f.capacity == null) continue;   // 找不到 def 时原版已经报错
                if (!CanHaveFloor(f.capacity))
                {
                    yield return $"{parentDef?.defName}: capacityFloors cannot set {f.capacity.defName}; a frame can only stand in for capacities an unconscious pawn loses, such as Moving and Manipulation";
                }
                if (f.level <= 0f || f.level > 1f) yield return $"{parentDef?.defName}: capacity floor for {f.capacity.defName} must be within 0~1";
            }
            if (FloorFor(PawnCapacityDefOf.Moving) <= PawnCapacityDefOf.Moving.minForCapable)
            {
                yield return $"{parentDef?.defName}: mobility assist needs a Moving floor above {PawnCapacityDefOf.Moving.minForCapable}, otherwise the pilot stays downed";
            }
        }
    }

    // 行动辅助（功能 C）：机体代替驾驶员不能动的肢体。穿着时移动、操作不低于下限，
    // 缺肢也能穿上全部模块；无法行动的人由搬运者或医生在龙门架送上机。
    public class CapabilityWorker_MobilityAssist : CapabilityWorker
    {
        private static readonly CapabilityProps_MobilityAssist Defaults = new();

        private static IEnumerable<CapabilityProps_MobilityAssist> AllProps(CapabilitySet set)
        {
            foreach (CapabilityProps p in set.PropsFor(CapabilityDefOf.MF_Cap_MobilityAssist))
            {
                yield return p as CapabilityProps_MobilityAssist ?? Defaults;
            }
        }

        public static bool Provides(CapabilitySet set) => set != null && set.Has(CapabilityDefOf.MF_Cap_MobilityAssist);

        // 多个来源时取最高的下限
        public static float FloorFor(CapabilitySet set, PawnCapacityDef capacity)
        {
            float best = 0f;
            if (!Provides(set)) return best;
            foreach (CapabilityProps_MobilityAssist p in AllProps(set)) best = Mathf.Max(best, p.FloorFor(capacity));
            return best;
        }

        // 没有机体就站不起来的驾驶员
        public static bool DependsOnFrame(Pawn pilot)
        {
            return pilot?.health != null && !pilot.Dead
                && MobilityAssistUtility.LevelWithoutFrame(pilot, PawnCapacityDefOf.Moving) <= PawnCapacityDefOf.Moving.minForCapable;
        }

        // 多个来源时取最快的
        public override float BoardingTimeFactor(Pawn pilot, BoardingContext context, CapabilitySet set)
        {
            return context == BoardingContext.Assisted ? AllProps(set).Min(p => p.assistedBoardingFactor) : 1f;
        }

        // 自动下机会让他们倒在龙门架上，所以只接受玩家的命令
        public override bool AllowsAutoGearDown(Pawn pilot, CapabilitySet set) => !DependsOnFrame(pilot);

        public override string GearDownWarningText(Pawn pilot, CapabilitySet set)
        {
            return DependsOnFrame(pilot) ? "MF_Cap_MobilityAssist_GearOffWarning".Translate(pilot.LabelShort) : (string)null;
        }

        public override void Notify_GearedDown(Pawn pilot, CapabilitySet set)
        {
            MobilityAssistUtility.RefreshPilot(pilot);
        }

        public override IEnumerable<Gizmo> GetGantryGizmos(Building_MaintenanceBay bay, CapabilitySet set) => bay.GetAssistGizmos();

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats(CapabilitySet set)
        {
            List<string> floors = [];
            foreach (PawnCapacityDef c in DefDatabase<PawnCapacityDef>.AllDefsListForReading.OrderBy(c => c.listOrder))
            {
                float floor = FloorFor(set, c);
                if (floor > 0f) floors.Add(c.LabelCap + " " + floor.ToStringPercent());
            }
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "MF_CapacityFloors".Translate(), floors.ToCommaList(),
                "MF_CapacityFloors_Desc".Translate(), 4970);
        }
    }

    public static class MobilityAssistUtility
    {
        // 计算「没有机体时」的能力值时暂停套用下限
        internal static bool suppressFloors;

        // 正在检查或穿戴的驾驶员：对他们来说，缺肢不影响穿戴机体模块
        internal static Pawn ignoreMissingPartsFor;

        public static float LevelWithoutFrame(Pawn pawn, PawnCapacityDef capacity)
        {
            bool previous = suppressFloors;
            suppressFloors = true;
            try
            {
                return PawnCapacityUtility.CalculateCapacityLevel(pawn.health.hediffSet, capacity);
            }
            finally
            {
                suppressFloors = previous;
            }
        }

        // 能力来源改变（上机、下机、模块损坏）后重新判定倒地或起身
        public static void RefreshPilot(Pawn pilot)
        {
            if (pilot?.health == null || pilot.Dead) return;
            pilot.health.capacities.Notify_CapacityLevelsDirty();
            // 读档途中、龙门架的假人、不在地图上的驾驶员只清快取
            if (Scribe.mode != LoadSaveMode.Inactive || !pilot.Spawned || Building_MaintenanceBay.PawnInBuilding(pilot)) return;
            pilot.health.CheckForStateChange(null, null);
        }

        // 身体部位检查；assisted 时缺肢不算，但种族限制（例如 HAR 加在同一个方法上的检查）照样有效
        public static bool HasPartsToWear(Pawn pawn, ThingDef module, bool assisted)
        {
            if (!assisted) return ApparelUtility.HasPartsToWear(pawn, module);
            Pawn previous = ignoreMissingPartsFor;
            ignoreMissingPartsFor = pawn;
            try
            {
                return ApparelUtility.HasPartsToWear(pawn, module);
            }
            finally
            {
                ignoreMissingPartsFor = previous;
            }
        }

        // 穿上一个模块。走原版的 Wear()，冲突的衣物、其他模组的补丁都照常处理
        public static void WearModule(Pawn pawn, Apparel module, bool assisted)
        {
            Pawn previous = ignoreMissingPartsFor;
            if (assisted) ignoreMissingPartsFor = pawn;
            try
            {
                pawn.apparel.Wear(module, true, locked: true);
            }
            finally
            {
                ignoreMissingPartsFor = previous;
            }
        }
    }
}
