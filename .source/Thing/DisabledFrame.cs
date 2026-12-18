// 当白昼倾坠之时
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 核心归零后的瘫痪机体（§7.4）：内含全部模块（穿戴形态，包括已损坏的核心），可以拖回龙门架或原地拆解。
    // 没有仓储分类、不可指定搬运，所以一般搬运不会把它丢进仓库，只由 WorkGiver_HaulDisabledFrame 送去龙门架。
    public class DisabledFrame : ThingWithComps, IThingHolder
    {
        protected ThingOwner<Apparel> innerContainer;

        // 机体原本所属的派系；不是玩家派系的就是鹵获品（§7.5）
        public Faction originFaction;

        public DisabledFrame()
        {
            innerContainer = new ThingOwner<Apparel>(this, false, LookMode.Deep);
        }

        public static DisabledFrame Make(Faction origin)
        {
            DisabledFrame frame = (DisabledFrame)ThingMaker.MakeThing(ThingDefOf.MF_DisabledFrame);
            frame.originFaction = origin;
            return frame;
        }

        #region 内容物

        public ThingOwner GetDirectlyHeldThings() => innerContainer;

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public List<Apparel> Modules => innerContainer.InnerListForReading;

        public Exosuit_Core Core => Modules.OfType<Exosuit_Core>().FirstOrDefault();

        public bool IsForeign => originFaction != Faction.OfPlayerSilentFail;

        // 鹵获规则只管外来机体；「直接可用」时和我方机体相同
        public bool TreatAsCaptured => IsForeign && ExosuitSettings.Instance.enemyFrameCapture != EnemyFrameCapture.Free;

        public float TotalMass => Modules.Sum(m => m.GetStatValue(StatDefOf.Mass));

        public void AddModule(Apparel module)
        {
            if (module == null || module.Destroyed) return;
            if (!innerContainer.TryAddOrTransfer(module, false))
            {
                Log.Error($"[Exosuit] {this} could not store module {module}.");
            }
        }

        // 刚放到地图上时呼叫：外来机体预设禁止，避免殖民者在战斗中冲出去搬（§7.5）
        public void Notify_Created()
        {
            if (IsForeign && Spawned)
            {
                this.SetForbidden(true, warnOnFail: false);
            }
        }

        // 没用上的空机体（例如驾驶员弹不出来）直接丢弃
        public void DiscardEmpty()
        {
            if (Destroyed || Spawned || innerContainer.Any) return;
            Destroy(DestroyMode.Vanish);
        }

        // 原地拆解（§7.4）：我方机体的完好模块转回物品，其余拆成原料；回收 ×0.5
        public void SalvageInPlace()
        {
            Map map = MapHeld;
            IntVec3 pos = PositionHeld;
            bool captured = TreatAsCaptured;
            foreach (Apparel a in Modules.ToList())
            {
                List<Thing> outputs = captured
                    ? MechUtility.Salvage(a, MechUtility.InPlaceSalvageFactor)
                    : MechUtility.ConvertOrSalvage(a, MechUtility.InPlaceSalvageFactor);
                MechUtility.PlaceAll(outputs, pos, map, "salvaging disabled frame");
            }
            Destroy(DestroyMode.Vanish);
        }

        #endregion

        #region 显示

        public override string LabelNoCount
        {
            get
            {
                Exosuit_Core core = Core;
                return core == null ? base.LabelNoCount : (string)"MF_DisabledFrame_Label".Translate(core.def.label);
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new(base.GetInspectString());
            void Line(string text)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(text);
            }
            int wrecked = Modules.Count(m => m.IsWreckedModule());
            Line("MF_DisabledFrame_Modules".Translate(Modules.Count, wrecked));
            Line("MF_DisabledFrame_Mass".Translate(TotalMass.ToStringMass()));
            if (IsForeign)
            {
                Line("MF_DisabledFrame_Origin".Translate(originFaction?.Name ?? "MF_DisabledFrame_NoFaction".Translate().ToString()));
                Line(("MF_EnemyCapture_" + ExosuitSettings.Instance.enemyFrameCapture + "_Desc").Translate());
            }
            return sb.ToString();
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption o in base.GetFloatMenuOptions(selPawn)) yield return o;
            if (selPawn?.Faction != Faction.OfPlayer || !Spawned) yield break;

            // 拖回龙门架
            string haulLabel = "MF_HaulFrameToGantry".Translate();
            AcceptanceReport haul = DisabledFrameUtility.CanHaul(selPawn, this, forced: true, ignoreForbidden: true);
            Building_MaintenanceBay bay = haul ? DisabledFrameUtility.FindBayFor(selPawn, this, forced: true) : null;
            if (!haul)
            {
                yield return new FloatMenuOption(haulLabel + ": " + haul.Reason, null);
            }
            else if (bay == null)
            {
                yield return new FloatMenuOption(haulLabel + ": " + "MF_NoGantryForFrame".Translate(), null);
            }
            else
            {
                yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(haulLabel, () =>
                {
                    Job job = JobMaker.MakeJob(JobDefOf.WG_HaulDisabledFrame, this, bay);
                    job.count = 1;
                    job.ignoreForbidden = true;
                    selPawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                }), selPawn, this);
            }

            // 原地拆解回收
            string salvageLabel = "MF_SalvageFrameInPlace".Translate();
            if (selPawn.WorkTypeIsDisabled(WorkTypeDefOf.Crafting))
            {
                yield return new FloatMenuOption(salvageLabel + ": " + "CannotPrioritizeWorkTypeDisabled".Translate(WorkTypeDefOf.Crafting.gerundLabel), null);
            }
            else if (!selPawn.CanReserveAndReach(this, PathEndMode.ClosestTouch, Danger.Deadly, 1, -1, null, true))
            {
                yield return new FloatMenuOption(salvageLabel + ": " + "CannotReach".Translate(), null);
            }
            else
            {
                yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(salvageLabel, () =>
                {
                    Job job = JobMaker.MakeJob(JobDefOf.WG_SalvageDisabledFrame, this);
                    job.ignoreForbidden = true;
                    selPawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                }), selPawn, this);
            }
        }

        #endregion

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // 被打爆时，内含模块全部以残骸比例回收（§7.4）
            if (mode == DestroyMode.KillFinalize && MapHeld != null)
            {
                Map map = MapHeld;
                IntVec3 pos = PositionHeld;
                foreach (Apparel a in Modules.ToList())
                {
                    MechUtility.PlaceAll(MechUtility.Salvage(a), pos, map, "disabled frame destroyed");
                }
            }
            innerContainer.ClearAndDestroyContents();
            base.Destroy(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref innerContainer, "innerContainer", this);
            Scribe_References.Look(ref originFaction, "originFaction");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                innerContainer ??= new ThingOwner<Apparel>(this, false, LookMode.Deep);
            }
        }
    }

    public static class DisabledFrameUtility
    {
        public static AcceptanceReport CanHaul(Pawn pawn, DisabledFrame frame, bool forced, bool ignoreForbidden = false)
        {
            if (frame == null || frame.Destroyed) return false;
            if (frame.IsForeign && ExosuitSettings.Instance.enemyFrameCapture == EnemyFrameCapture.Forbidden)
            {
                return "MF_Frame_CaptureForbidden".Translate();
            }
            if (!ignoreForbidden && frame.IsForbidden(pawn)) return "ForbiddenLower".Translate();
            if (frame.IsBurning()) return "BurningLower".Translate();
            if (!pawn.CanReserve(frame, 1, -1, null, forced)) return "Reserved".Translate();
            if (pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling)) return "CannotPrioritizeWorkTypeDisabled".Translate(WorkTypeDefOf.Hauling.gerundLabel);
            return true;
        }

        // 最近一座能收瘫痪机体的空龙门架（以机体位置计算距离）
        public static Building_MaintenanceBay FindBayFor(Pawn pawn, DisabledFrame frame, bool forced = false)
        {
            Map map = frame.MapHeld;
            if (map == null) return null;
            IEnumerable<Building_MaintenanceBay> bays = map.GetMapBays()
                .Where(b => b.CanReceiveFrame(frame).Accepted && !b.IsForbidden(pawn) && pawn.CanReserve(b, 1, -1, null, forced));
            return GenClosest.ClosestThing_Global_Reachable(frame.PositionHeld, map, bays, PathEndMode.InteractionCell,
                TraverseParms.For(pawn), 9999f) as Building_MaintenanceBay;
        }
    }
}
