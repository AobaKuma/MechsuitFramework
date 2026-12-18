using RimWorld;
using RimWorld.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.Sound;


namespace Exosuit
{
    public class CompSuitModule : ThingComp, IReloadableComp
    {
        public CompProperties_ExosuitModule Props
        {
            get
            {
                return props as CompProperties_ExosuitModule;
            }
        }
        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref remainingCharges, "wc_remainingCharges", -999);
            Scribe_Values.Look(ref hp, "wc_hp", -1);
            Scribe_Values.Look(ref wrecked, "wc_wrecked", false);
            // 存下 hp 所用的结构值倍率；读档时倍率不同就按比例换算，不会因为改设定扣血或补血
            // PostLoadInit 是另一次 ExposeData 呼叫，读到的倍率要放在字段里才留得到那时
            if (Scribe.mode == LoadSaveMode.Saving) savedHpMult = maxhpMult > 0f ? maxhpMult : StructureMultiplier;
            Scribe_Values.Look(ref savedHpMult, "wc_hpMult", 1f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (remainingCharges == -999) remainingCharges = 0;
                if (parent is Apparel && hp >= 0 && !Mathf.Approximately(savedHpMult, StructureMultiplier))
                {
                    int oldMax = ComputeMaxHP(savedHpMult);
                    int newMax = MaxHP;
                    hp = RescaleHP(hp, oldMax, newMax);
                }
            }
        }

        #region 完全损坏（§7）

        // 耐久归零后的完全损坏：失去所有功能、不能修理，只能拆下回收原料
        public bool Wrecked => wrecked;
        private bool wrecked;

        // 伤害分配时的耐久下限。开启完全损坏时一般模块可以打到 0；可脱离模块维持原本的下限（§7.1）
        public virtual int DamageFloor => ExosuitSettings.Instance.enableModuleWreck ? 0 : 1;

        public bool IsCoreFrame => Props.occupiedSlots?.Any(s => s.isCoreFrame) ?? false;

        // 只改状态，后果（武器、能力、事件）由 Exosuit_Core 处理
        public void SetWrecked(bool value)
        {
            wrecked = value;
            if (value) hp = 0;
        }

        #endregion

        #region 结构值倍率（§8.2）

        public static float StructureMultiplier => ExosuitSettings.Instance?.structureMultiplier ?? 1f;

        private float maxhpMult = -1f;
        private float savedHpMult = 1f;

        private int ComputeMaxHP(float mult)
        {
            // ItemDef 未配置时回退到自身血量，避免 NRE 让 maxhp 停在 -1
            float m = parent is Apparel
                ? (Props?.ItemDef?.BaseMaxHitPoints ?? parent.MaxHitPoints)
                : parent.MaxHitPoints;
            if (parent.TryGetQuality(out var qc))
                m *= MechUtility.qualityToHPFactor[qc];
            m *= mult;
            return Mathf.Max(1, Mathf.FloorToInt(m));
        }

        private int RescaleHP(int current, int oldMax, int newMax)
        {
            if (current >= oldMax) return newMax;
            if (current <= 0) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(current * (float)newMax / oldMax), 1, newMax);
        }

        #endregion
        //public bool NeedMaintenance => NeedAmmo || NeedRepair;
        public bool NeedMaintenance => NeedRepair;
        public bool NeedAmmo => hasReloadableProps && remainingCharges < MaxCharges;
        public bool NeedRepair => !wrecked && parent.HitPoints < parent.MaxHitPoints;
        public List<SlotDef> Slots => Props.occupiedSlots;

        public ThingDef AmmoDef => ammoDef;
        public int MaxCharges => maxCharges;
        public int RemainingCharges
        {
            get => remainingCharges;
            set => remainingCharges = value;
        }
        public int NeedAmmoCount => (MaxCharges - RemainingCharges) * ammoCountPerCharge;
        public Thing ReloadableThing => parent;
        public int BaseReloadTicks => baseReloadTicks;
        public string LabelRemaining => string.Format("{0} / {1}", RemainingCharges, MaxCharges);
        public bool NeedsReload(bool allowForceReload)
        {
            if (ammoDef == null)
            {
                return false;
            }
            if (ammoCountToRefill == 0)
            {
                return RemainingCharges != MaxCharges;
            }
            if (!allowForceReload)
            {
                return RemainingCharges == 0;
            }
            return RemainingCharges != MaxCharges;
        }
        public int MinAmmoNeeded(bool allowForcedReload)
        {
            if (!NeedsReload(allowForcedReload))
            {
                return 0;
            }
            if (ammoCountToRefill != 0)
            {
                return ammoCountToRefill;
            }
            return ammoCountPerCharge;
        }

        public int MaxAmmoNeeded(bool allowForcedReload)
        {
            if (!NeedsReload(allowForcedReload))
            {
                return 0;
            }
            if (ammoCountToRefill != 0)
            {
                return ammoCountToRefill;
            }
            return ammoCountPerCharge * (MaxCharges - RemainingCharges);
        }
        public int MaxAmmoAmount()
        {
            if (ammoDef == null)
            {
                return 0;
            }
            if (ammoCountToRefill == 0)
            {
                return ammoCountPerCharge * MaxCharges;
            }
            return ammoCountToRefill;
        }

        public void ReloadFrom(Thing ammo)
        {
            if (!NeedsReload(true))
            {
                return;
            }
            if (ammoCountToRefill != 0)
            {
                if (ammo.stackCount < ammoCountToRefill)
                {
                    return;
                }
                ammo.SplitOff(ammoCountToRefill).Destroy(DestroyMode.Vanish);
                RemainingCharges = MaxCharges;
            }
            else
            {
                if (ammo.stackCount < ammoCountPerCharge)
                {
                    return;
                }
                int num = Mathf.Clamp(ammo.stackCount / ammoCountPerCharge, 0, MaxCharges - RemainingCharges);
                ammo.SplitOff(num * ammoCountPerCharge).Destroy(DestroyMode.Vanish);
                RemainingCharges += num;
            }
            soundReload?.PlayOneShot(new TargetInfo(parent.PositionHeld, parent.MapHeld, false));
        }

        public string DisabledReason(int minNeeded, int maxNeeded) => "";

        public bool CanBeUsed(out string reason) { reason = ""; return false; }
        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (!parent.def.IsApparel && Props.EquipedThingDef != null)
            {
                var def = Props.EquipedThingDef;
                var cp = def.GetCompProperties<CompProperties_ApparelReloadable>();
                if (cp != null)
                {
                    hasReloadableProps = true;
                    ammoDef = cp.ammoDef;
                    ammoCountToRefill = cp.ammoCountToRefill;
                    ammoCountPerCharge = cp.ammoCountPerCharge;
                    baseReloadTicks = cp.baseReloadTicks;
                    replenishAfterCooldown = cp.replenishAfterCooldown;
                    soundReload = cp.soundReload;
                    maxCharges = cp.maxCharges;
                }
            }
        }
        public virtual int HP
        {
            get
            {
                if (parent is Apparel)
                {
                    // 装备形态的模块只有经由 Conversion / 读档才会写入 hp。
                    // 直接 ThingMaker.MakeThing 生成的模块会停留在哨兵值 -1，
                    // 被 Exosuit_Core.RefreshHP 累加后就变成负数耐久（N 个模块 = -N）。
                    // 这里做惰性初始化，保证任何生成路径都拿到满耐久。
                    // 先读 MaxHP：结构值倍率改过时会顺便按比例换算 hp
                    int max = MaxHP;
                    if (hp < 0) hp = max;
                    return hp;
                }
                return parent.HitPoints;
            }
            set
            {
                if (parent is Apparel)
                {
                    hp = value;
                    return;
                }
                parent.HitPoints = value;
            }
        }
        // 穿戴形态的上限 = 物品耐久 × 品质系数 × 结构值倍率（设定）
        public int MaxHP
        {
            get
            {
                float mult = parent is Apparel ? StructureMultiplier : 1f;
                if (maxhp < 0 || !Mathf.Approximately(mult, maxhpMult))
                {
                    int newMax = ComputeMaxHP(mult);
                    if (maxhp > 0 && parent is Apparel && hp >= 0 && newMax != maxhp)
                    {
                        hp = RescaleHP(hp, maxhp, newMax);
                    }
                    maxhp = newMax;
                    maxhpMult = mult;
                }

                return maxhp;
            }
        }

        public bool hasReloadableProps;
        public ThingDef ammoDef;
        public int ammoCountToRefill;
        public int ammoCountPerCharge;
        public int baseReloadTicks = 60;
        public bool replenishAfterCooldown;
        public SoundDef soundReload;
        public int remainingCharges;
        public int maxCharges;
        private int hp = -1;
        private int maxhp = -1;

        public override string CompInspectStringExtra()
        {
            string s = base.CompInspectStringExtra();
            if (hasReloadableProps)
            {
                s += LabelRemaining;
            }
            if (wrecked)
            {
                if (!s.NullOrEmpty()) s += "\n";
                s += "MF_ModuleWrecked_Inspect".Translate();
            }
            return s;
        }

        public override string TransformLabel(string label)
        {
            label = base.TransformLabel(label);
            return wrecked ? (string)"MF_WreckedLabel".Translate(label) : label;
        }
    }
    public class CompProperties_ExosuitModule : CompProperties
    {
        public CompProperties_ExosuitModule()
        {
            compClass = typeof(CompSuitModule);
        }
        public ThingDef EquipedThingDef;//提供的裝備
        public ThingDef ItemDef;//物品def
        public List<SlotDef> occupiedSlots;//占用的格子
        public List<SlotDef> disabledSlots;//核心禁用的格子
        public float repairEfficiency = 0.01f;//作為物品被修理的效率
        public List<CapabilityProps> capabilities;//模塊提供的能力，正式用法是寫在 Core 槽的核心框架上（§2.1）
        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            if (capabilities != null)
            {
                foreach (CapabilityProps p in capabilities)
                {
                    if (p == null) continue;
                    foreach (string e in p.ConfigErrors(parentDef)) yield return e;
                }
            }
            foreach (string e in BaseConfigErrors(parentDef)) yield return e;
        }
        private IEnumerable<string> BaseConfigErrors(ThingDef parentDef)
        {
            if (occupiedSlots.NullOrEmpty())
            {
                return base.ConfigErrors(parentDef).Append("No proper slot");
            }
            if (occupiedSlots.GroupBy(slot => slot.uiPriority).Any(g => g.Count() > 1))
            {
                return base.ConfigErrors(parentDef).Append("Defined occupiedSlots are using duplicated uiPriority");
            }
            return base.ConfigErrors(parentDef);
        }
    }
}
