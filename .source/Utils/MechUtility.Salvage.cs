// 当白昼倾坠之时
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 完全损坏模块的回收（§7.2）
    public static partial class MechUtility
    {
        // 原地拆解（不经龙门架）的额外倍率
        public const float InPlaceSalvageFactor = 0.5f;

        public static bool IsWreckedModule(this Thing t)
        {
            return t is ThingWithComps twc && twc.TryGetComp(out CompSuitModule comp) && comp.Wrecked;
        }

        // 回收比例沿用原版建筑拆除：物品形态 def 的 resourcesFractionWhenDeconstructed（预设 0.5），再乘额外倍率
        public static float SalvageFraction(Thing module, float extraFactor = 1f)
        {
            return Mathf.Clamp01(SalvageItemDef(module).resourcesFractionWhenDeconstructed * extraFactor);
        }

        // 穿戴形态查 ItemDef，成本与回收比例都以物品形态为准
        private static ThingDef SalvageItemDef(Thing module)
        {
            if (module is Apparel && module.IsModule(out CompSuitModule comp) && comp.Props?.ItemDef != null)
            {
                return comp.Props.ItemDef;
            }
            return module.def;
        }

        public static List<ThingDefCountClass> SalvageCostBase(Thing module)
        {
            ThingDef itemDef = SalvageItemDef(module);
            ThingDef stuff = itemDef.MadeFromStuff ? (module.Stuff ?? GenStuff.DefaultStuffFor(itemDef)) : null;
            return itemDef.CostListAdjusted(stuff, errorOnNullStuff: false) ?? [];
        }

        // 预估产出，给介面显示；随机取整前的期望值
        public static List<ThingDefCountClass> SalvageEstimate(Thing module, float extraFactor = 1f)
        {
            float fraction = SalvageFraction(module, extraFactor);
            List<ThingDefCountClass> result = [];
            foreach (ThingDefCountClass cost in SalvageCostBase(module))
            {
                int count = Mathf.RoundToInt(cost.count * fraction);
                if (count > 0) result.Add(new ThingDefCountClass(cost.thingDef, count));
            }
            return result;
        }

        public static string SalvageEstimateString(Thing module, float extraFactor = 1f)
        {
            List<ThingDefCountClass> list = SalvageEstimate(module, extraFactor);
            if (list.Count == 0) return "MF_Salvage_Nothing".Translate();
            return list.Select(c => c.thingDef.LabelCap + " x" + c.count).ToCommaList();
        }

        // 把模块拆成原料：销毁模块，返回尚未生成在地图上的产物
        public static List<Thing> Salvage(Thing module, float extraFactor = 1f)
        {
            List<Thing> products = [];
            if (module == null) return products;
            float fraction = SalvageFraction(module, extraFactor);
            foreach (ThingDefCountClass cost in SalvageCostBase(module))
            {
                int count = GenMath.RoundRandom(cost.count * fraction);
                while (count > 0)
                {
                    Thing t = ThingMaker.MakeThing(cost.thingDef);
                    t.stackCount = Mathf.Min(count, cost.thingDef.stackLimit);
                    count -= t.stackCount;
                    products.Add(t);
                }
            }
            // 武器架上的武器不属于模块的原料，原样交还
            if (CompWeaponRack.TakeStoredFrom(module) is Thing racked) products.Add(racked);
            module.holdingOwner?.Remove(module);
            if (!module.Destroyed) module.Destroy();
            return products;
        }

        // 模块离开机体时的统一去向：完好的转回物品形态，完全损坏的拆成原料
        public static List<Thing> ConvertOrSalvage(Thing module, float salvageFactor = 1f)
        {
            if (module == null) return [];
            if (module.IsWreckedModule())
            {
                return Salvage(module, salvageFactor);
            }
            Thing item = module.IsModule() ? module.Conversion() : module;
            return item == null ? [] : [item];
        }

        public static void PlaceAll(IEnumerable<Thing> things, IntVec3 pos, Map map, string context = null)
        {
            foreach (Thing t in things)
            {
                if (t == null || t.Destroyed) continue;
                t.holdingOwner?.Remove(t);
                if (map == null || !GenPlace.TryPlaceThing(t, pos, map, ThingPlaceMode.Near))
                {
                    Log.Error($"[Exosuit] Could not place {t}{(context == null ? "" : " (" + context + ")")}.");
                }
            }
        }
    }
}
