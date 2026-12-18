using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 模块能力：模块（正式用法是 Core 槽的核心框架）在 XML 宣告自己提供的能力，
    // 框架在上下机、重算模块、Gizmo、下机判定等时机调用能力 worker。见 Docs/UpdatePlan.md §2.1。
    public class ModuleCapabilityDef : Def
    {
        public Type workerClass = typeof(CapabilityWorker);

        // 模块完全损坏后是否仍然生效（功能 E）
        public bool persistsWhenWrecked = false;

        [Unsaved]
        private CapabilityWorker workerInt;

        public CapabilityWorker Worker
        {
            get
            {
                if (workerInt == null)
                {
                    workerInt = (CapabilityWorker)Activator.CreateInstance(workerClass);
                    workerInt.def = this;
                }
                return workerInt;
            }
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (workerClass == null || !typeof(CapabilityWorker).IsAssignableFrom(workerClass))
            {
                yield return $"workerClass {workerClass?.FullName ?? "null"} is not a CapabilityWorker";
            }
        }
    }

    // 能力参数：挂在模块上，写法同 CompProperties。没有参数的能力直接用这个基类。
    public class CapabilityProps
    {
        public ModuleCapabilityDef def;

        public virtual IEnumerable<string> ConfigErrors(Def parentDef)
        {
            if (def == null) yield return $"{parentDef?.defName}: capability entry has no def";
        }
    }

    // 能力行为：全部有默认实现，子类只覆写需要的部分。
    // 每个 def 只有一个 worker 实例，参数从 CapabilitySet.PropsFor(def) 读取（同一能力可能有多个来源）。
    public class CapabilityWorker
    {
        public ModuleCapabilityDef def;

        public virtual AcceptanceReport CanGearUp(Pawn pilot, Building_MaintenanceBay bay, CapabilitySet set) => true;
        public virtual AcceptanceReport CanGearDown(Pawn pilot, CapabilitySet set) => true;

        // 驾驶员被彈出（§2.7）前的权限检查
        public virtual bool AllowsEject(Pawn pilot, EjectReason reason, CapabilitySet set) => true;

        // 乘在登机时间上的倍率（§2.6）
        public virtual float BoardingTimeFactor(Pawn pilot, BoardingContext context, CapabilitySet set) => 1f;

        // 只有手动登机才需要确认；返回 null 表示不需要
        public virtual string BoardingConfirmationText(Pawn pilot, CapabilitySet set) => null;

        // 自动登机（时间表「与机体共事」等）是否允许
        public virtual bool AllowsAutoBoarding(Pawn pilot, CapabilitySet set) => true;

        // 自动下机（时间表切换等）是否允许；玩家的命令不看这个
        public virtual bool AllowsAutoGearDown(Pawn pilot, CapabilitySet set) => true;

        // 玩家下令下机前要确认的后果；返回 null 表示不需要
        public virtual string GearDownWarningText(Pawn pilot, CapabilitySet set) => null;

        public virtual void Notify_GearedUp(Pawn pilot, Exosuit_Core core, CapabilitySet set) { }
        public virtual void Notify_GearedDown(Pawn pilot, CapabilitySet set) { }

        public virtual IEnumerable<Gizmo> GetPilotGizmos(Pawn pilot, Exosuit_Core core, CapabilitySet set) { yield break; }
        public virtual IEnumerable<Gizmo> GetGantryGizmos(Building_MaintenanceBay bay, CapabilitySet set) { yield break; }

        public virtual IEnumerable<StatDrawEntry> SpecialDisplayStats(CapabilitySet set) { yield break; }
    }

    // 机体上所有能力的汇总。Exosuit_Core 在 ModuleRecache 时重建，龙门架在 TryUpdateCache 时重建一份预览。
    public class CapabilitySet
    {
        public static readonly CapabilitySet Empty = new();

        private readonly Dictionary<ModuleCapabilityDef, List<CapabilityProps>> byDef = [];
        private readonly List<ModuleCapabilityDef> order = [];

        public bool Any => order.Count > 0;
        public IReadOnlyList<ModuleCapabilityDef> Defs => order;
        public IEnumerable<CapabilityWorker> Workers => order.Select(d => d.Worker);

        public bool Has(ModuleCapabilityDef def) => def != null && byDef.ContainsKey(def);

        public IReadOnlyList<CapabilityProps> PropsFor(ModuleCapabilityDef def)
        {
            return def != null && byDef.TryGetValue(def, out var list) ? list : (IReadOnlyList<CapabilityProps>)Array.Empty<CapabilityProps>();
        }

        public bool TryGet<T>(ModuleCapabilityDef def, out T props) where T : CapabilityProps
        {
            props = null;
            if (def == null || !byDef.TryGetValue(def, out var list)) return false;
            foreach (CapabilityProps p in list)
            {
                if (p is T t)
                {
                    props = t;
                    return true;
                }
            }
            return false;
        }

        public CapabilitySet Copy()
        {
            CapabilitySet copy = new();
            foreach (ModuleCapabilityDef d in order)
            {
                foreach (CapabilityProps p in byDef[d]) copy.Add(p);
            }
            return copy;
        }

        public void Clear()
        {
            byDef.Clear();
            order.Clear();
        }

        public void Add(CapabilityProps props)
        {
            if (props?.def == null) return;
            if (!byDef.TryGetValue(props.def, out var list))
            {
                list = [];
                byDef[props.def] = list;
                order.Add(props.def);
            }
            list.Add(props);
        }

        // 从一组模块（穿戴形态）收集能力：核心的 ExosuitExt.grantedCapabilities、每个模块的 capabilities，
        // 以及旧字段 ExosuitExt.CanGearOff == false 隐含的永久锁定。
        public void Rebuild(IEnumerable<Thing> modules)
        {
            Clear();
            if (modules == null) return;
            foreach (Thing m in modules)
            {
                if (m == null) continue;
                // 完全损坏的模块只保留标记 persistsWhenWrecked 的能力（§7.1）
                bool wrecked = m.IsWreckedModule();
                if (m is Exosuit_Core core && core.Extesnsion is ExosuitExt ext)
                {
                    if (ext.grantedCapabilities != null)
                    {
                        foreach (CapabilityProps p in ext.grantedCapabilities)
                        {
                            if (!wrecked || (p.def?.persistsWhenWrecked ?? false)) Add(p);
                        }
                    }
                    if (!ext.CanGearOff && CapabilityDefOf.MF_Cap_PermanentLink != null && !Has(CapabilityDefOf.MF_Cap_PermanentLink))
                    {
                        Add(new CapabilityProps_PermanentLink { def = CapabilityDefOf.MF_Cap_PermanentLink });
                    }
                }
                if (m.TryGetComp(out CompSuitModule comp) && comp.Props?.capabilities != null)
                {
                    foreach (CapabilityProps p in comp.Props.capabilities)
                    {
                        if (!wrecked || (p.def?.persistsWhenWrecked ?? false)) Add(p);
                    }
                }
            }
        }

        // 资讯卡用：列出能力名称与说明
        public IEnumerable<StatDrawEntry> DisplayStats()
        {
            if (!Any) yield break;
            string labels = order.Select(d => d.LabelCap.Resolve()).ToCommaList();
            string desc = "MF_Capabilities_Desc".Translate() + "\n\n" + order.Select(d => d.LabelCap.Resolve() + ": " + d.description).ToLineList(" - ");
            yield return new StatDrawEntry(StatCategoryDefOf.Apparel, "MF_Capabilities".Translate(), labels, desc, 4990);
            foreach (CapabilityWorker w in Workers)
            {
                foreach (StatDrawEntry e in w.SpecialDisplayStats(this)) yield return e;
            }
        }
    }

    [DefOf]
    public static class CapabilityDefOf
    {
        static CapabilityDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(CapabilityDefOf));
        }

        public static ModuleCapabilityDef MF_Cap_PermanentLink;
        public static ModuleCapabilityDef MF_Cap_FieldBoarding;
        public static ModuleCapabilityDef MF_Cap_MobilityAssist;
        public static ModuleCapabilityDef MF_Cap_Unmanned;
    }

    public static class CapabilityUtility
    {
        public static CapabilitySet Capabilities(this Pawn pawn)
        {
            return pawn != null && pawn.TryGetExosuitCore(out Exosuit_Core core) ? core.Capabilities : CapabilitySet.Empty;
        }

        public static bool HasCapability(this Pawn pawn, ModuleCapabilityDef def) => pawn.Capabilities().Has(def);
    }
}
