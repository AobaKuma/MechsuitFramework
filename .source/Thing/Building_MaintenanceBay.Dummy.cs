using System.Collections.Generic;
using System.Linq;
using System.Xml;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 龙门架假人：停机时模块的穿戴者与渲染载体
    // 存档只保存假人的衣物追踪器（也就是模块本体），假人本身不进存档、每次读档重建，
    // 所以其他模组把 Dummy 种族改坏也不会连带模块一起读丢。
    // 模块进出假人一律走 ThingOwner，避开 Wear() 的种族/身体/发育检查；放不进去就转成物品掉在旁边，绝不吞掉。
    public partial class Building_MaintenanceBay
    {
        private const string ModulesNode = "exosuitModules";
        private const string LegacyPawnNode = "cachedPawn";

        private Pawn dummy;
        public virtual Pawn Dummy => dummy ??= CreateDummy();

        private Pawn CreateDummy()
        {
            Pawn pawn = GantryDummyUtility.MakeDummy();
            pawn.rotationInt = Rotation.Opposite;
            pawnsInBuilding.Add(pawn);
            return pawn;
        }

        public static bool PawnInBuilding(Pawn pawn)
        {
            pawnsInBuilding.RemoveWhere(p => p == null || p.Destroyed);
            return pawnsInBuilding.Contains(pawn);
        }
        public static HashSet<Pawn> pawnsInBuilding = [];

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            LessonAutoActivator.TeachOpportunity(ConceptDef.Named("WG_Gantry_LinkBuilding"), OpportunityType.GoodToKnow);
        }

        public Pawn_ApparelTracker DummyApparels
        {
            get => Dummy.apparel;
            private set
            {
                value.pawn = Dummy;
                Dummy.apparel = value;
            }
        }
        public List<Apparel> DummyModules => [.. ComponentsCache.ConvertAll(c => c.parent as Apparel)];

        #region 存档

        private void ExposeModules()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                // 从没生成过假人就说明架上没东西，不写节点，也避免存档时凭空生成 pawn
                if (dummy?.apparel == null) return;
                Pawn_ApparelTracker tracker = dummy.apparel;
                Scribe_Deep.Look(ref tracker, ModulesNode, dummy);
                return;
            }

            // 嵌套对象的交叉引用和 PostLoadInit 由读档器按注册顺序处理，这里只需要在 LoadingVars 建出来
            if (Scribe.mode != LoadSaveMode.LoadingVars) return;

            XmlNode parent = Scribe.loader.curXmlParent;
            XmlNode node = parent?[ModulesNode];
            bool legacy = false;
            if (node == null)
            {
                // 旧档的模块存在整个 cachedPawn 里：只读它的衣物追踪器，不还原旧假人本体，
                // 这样旧假人的种族/组件在当前模组环境下读不出来也不影响模块
                node = parent?[LegacyPawnNode]?["apparel"];
                legacy = node != null;
            }
            if (node == null) return;

            // 以新假人作为追踪器的主人来构造，读档时模块的 Wearer 一开始就指向新假人
            Pawn_ApparelTracker loaded = ScribeExtractor.SaveableFromNode<Pawn_ApparelTracker>(node, new object[] { Dummy });
            if (loaded == null)
            {
                Log.Error($"[Exosuit] {this}: failed to load parked exosuit modules{(legacy ? " from legacy save data" : "")}.");
                return;
            }
            DummyApparels = loaded;
        }

        #endregion

        #region 模块进出

        // 把模块放到假人身上；放不进去就转成物品掉落，返回 false
        protected bool TryPutOnDummy(Apparel apparel)
        {
            if (apparel == null || apparel.Destroyed) return false;
            if (apparel.Spawned) apparel.DeSpawn();
            // TryAddOrTransfer 同时处理"已从驾驶员身上移除"和"还在别的容器里"两种情况
            if (DummyApparels.GetDirectlyHeldThings().TryAddOrTransfer(apparel, false))
            {
                return true;
            }
            Log.Warning($"[Exosuit] {this} could not store module {apparel} on its dummy; dropping it instead.");
            DropModule(apparel);
            return false;
        }

        // 模块（穿戴形态或物品形态）转成物品放在龙门架旁
        protected Thing DropModule(Thing module)
        {
            if (module == null || module.Destroyed) return null;
            Map map = MapHeld;
            IntVec3 cell = Spawned ? InteractionCell : PositionHeld;
            if (module.IsWreckedModule())
            {
                // 完全损坏的模块没有物品形态，直接拆成原料（§7.2）
                List<Thing> products = MechUtility.Salvage(module);
                MechUtility.PlaceAll(products, cell, map, "salvaged module");
                return products.FirstOrDefault();
            }
            Thing item = module.def.IsApparel && module.IsModule() ? MechUtility.Conversion(module) : module;
            if (item == null) return null;
            item.holdingOwner?.Remove(item);

            if (map == null || !GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near))
            {
                Log.Error($"[Exosuit] {this} could not place module {item} on the map; it may be lost.");
                return null;
            }
            Messages.Message("WG_ModuleDroppedFromGantry".Translate(item.LabelCap), new TargetInfo(item), MessageTypeDefOf.NegativeEvent, false);
            return item;
        }

        // 龙门架被摧毁时，把假人身上的所有东西都还原成物品
        protected void EjectAllModules(Map map, IntVec3 pos)
        {
            if (dummy?.apparel == null || map == null) return;
            foreach (Apparel a in dummy.apparel.WornApparel.ToList())
            {
                // 龙门架被毁时，完全损坏的模块按原地拆解的比例回收
                MechUtility.PlaceAll(MechUtility.ConvertOrSalvage(a, MechUtility.InPlaceSalvageFactor), pos, map, "gantry destroyed");
            }
        }

        #endregion

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
            if (!HasGearCore) return;
            if (!Dummy.Drawer.renderer.renderTree.Resolved)
            {
                Dummy.Drawer.renderer.renderTree.EnsureInitialized(PawnRenderFlags.DrawNow);
            }
            Dummy.Drawer.renderer.DynamicDrawPhaseAt(phase, drawLoc.WithYOffset(1f), Rotation.Opposite, true);
        }
    }
}
