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
    // 对接模式（§2.2）：驾驶员不下机就站进龙门架，接受修理、装弹、治疗与手术。
    // 整备对象抽象成 MaintenanceSubject：有对接的驾驶员时是驾驶员，否则是架上的假人。
    public partial class Building_MaintenanceBay
    {
        private Pawn dockedPilot;

        // 能力预览：架上机体的能力，上机前就能看到（TryUpdateCache 时重建）
        public CapabilitySet PreviewCapabilities { get; } = new();

        // 对接中的驾驶员。条件不再成立（离开、下机、对接工作结束且没倒地）时视为没有对接，不改动字段，
        // 读取结果只取决于游戏状态，多人游戏下各端一致。
        public Pawn DockedPilot => dockedPilot != null && IsValidDocked(dockedPilot) ? dockedPilot : null;

        public bool IsOccupied => HasGearCore || DockedPilot != null || ReservedDrone != null;

        public IntVec3 DockCell => Position;

        // 在这里上下机时使用的情境；野外停机体会覆写
        public virtual GearContext GearContextHere => GearContext.Gantry;
        public virtual BoardingContext BoardingContextHere => BoardingContext.Gantry;

        public Pawn MaintenanceSubject => DockedPilot ?? Dummy;

        public Exosuit_Core SubjectCore
        {
            get
            {
                Pawn pilot = DockedPilot;
                if (pilot != null) return pilot.TryGetExosuitCore(out Exosuit_Core core) ? core : null;
                return Core;
            }
        }

        public IEnumerable<Apparel> SubjectModules
        {
            get
            {
                Pawn pilot = DockedPilot;
                if (pilot == null) return DummyModules;
                return pilot.apparel.WornApparel.Where(a => a.IsModule()).ToList();
            }
        }

        private bool IsValidDocked(Pawn p)
        {
            if (p.Dead || !p.Spawned || !Spawned || p.Map != Map || p.Position != DockCell) return false;
            if (!p.PawnWearingExosuitCore()) return false;
            // 倒地（例如手术麻醉、被搬回来）的驾驶员躺在龙门架上仍算对接
            if (p.Downed) return true;
            return p.CurJobDef == JobDefOf.WG_DockAtGantry && p.CurJob.targetA.Thing == this;
        }

        public AcceptanceReport CanDock(Pawn pilot)
        {
            if (!Ext.CanDock) return "MF_Dock_NotSupported".Translate();
            if (!Spawned) return false;
            if (pilot == null || !pilot.PawnWearingExosuitCore()) return "MF_Dock_NotPiloting".Translate();
            if (HasGearCore) return "WG_BayOccupied".Translate();
            if (ReservedDrone is Pawn drone) return "MF_Unmanned_Away".Translate(drone.LabelShort);
            Pawn docked = DockedPilot;
            if (docked != null && docked != pilot) return "WG_BayOccupied".Translate();
            // 正在往空架上装机体
            if (pendingWorkPilot == null && pendingModuleWork.Count > 0) return "MF_Dock_PendingWork".Translate();
            return true;
        }

        public void Notify_PilotDocked(Pawn pilot)
        {
            dockedPilot = pilot;
        }

        public void Notify_PilotUndocked(Pawn pilot)
        {
            if (dockedPilot == pilot) dockedPilot = null;
            if (separationPilot == pilot) CancelForcedSeparation();
            if (pendingWorkPilot == pilot) CancelDockedWork(pilot);
        }

        // 对接的驾驶员已经没有需要龙门架处理的事
        public bool DockedPilotDone(Pawn pilot)
        {
            if (NeedRepair || NeedReload || NeedClearAmmoBackpack) return false;
            if (SeparationPilot != null || HasPendingModuleWork()) return false;
            if (Ext.CanTreat && DockedTreatmentUtility.NeedsTreatmentDock(pilot)) return false;
            // 医生或技师正在过来
            if (pilot.Map.reservationManager.IsReservedByAnyoneOf(pilot, Faction.OfPlayer)) return false;
            if (Map.reservationManager.IsReservedByAnyoneOf(this, Faction.OfPlayer)) return false;
            return true;
        }

        // 受伤自动对接用：最近、能治疗、这位驾驶员能对接的龙门架。
        // 优先顺序：指派给自己的、没有指派的、指派给别人的（暂借治疗）。已经对接的龙门架距离为 0，自然排第一。
        public static Building_MaintenanceBay FindTreatmentBayFor(Pawn pilot)
        {
            Map map = pilot.MapHeld;
            if (map == null) return null;
            List<Building_MaintenanceBay> candidates = map.GetMapBays().Where(b => b.Ext.CanTreat && !b.IsForbidden(pilot) && b.CanDock(pilot).Accepted).ToList();
            if (candidates.Count == 0) return null;

            TraverseParms traverse = TraverseParms.For(pilot);
            for (int tier = 0; tier < 3; tier++)
            {
                IEnumerable<Building_MaintenanceBay> group = candidates.Where(b => AssignmentTier(b, pilot) == tier);
                if (GenClosest.ClosestThing_Global_Reachable(pilot.Position, map, group, PathEndMode.OnCell, traverse, 9999f) is Building_MaintenanceBay found)
                {
                    return found;
                }
            }
            return null;
        }

        private static int AssignmentTier(Building_MaintenanceBay bay, Pawn pilot)
        {
            if (!bay.TryGetComp<CompAssignableToPawn_Parking>(out var comp) || comp.AssignedPawns.EnumerableNullOrEmpty()) return 1;
            return comp.AssignedPawns.Contains(pilot) ? 0 : 2;
        }

        // 驾驶员命令对接，或在龙门架内下令离开对接
        public static void OrderDock(Pawn pilot, Building_MaintenanceBay bay)
        {
            pilot.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.WG_DockAtGantry, bay), JobTag.Misc);
        }

        [SyncMethod]
        public void Undock()
        {
            Pawn pilot = DockedPilot;
            if (pilot == null) return;
            if (!pilot.Downed && pilot.CurJobDef == JobDefOf.WG_DockAtGantry)
            {
                pilot.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
            Notify_PilotUndocked(pilot);
        }

        private IEnumerable<Gizmo> GetDockingGizmos()
        {
            Pawn pilot = DockedPilot;
            if (pilot == null || !Faction.IsPlayer) yield break;

            yield return new Command_Action
            {
                defaultLabel = "MF_Undock".Translate(),
                defaultDesc = "MF_Undock_Desc".Translate(pilot.LabelShort),
                icon = Resources.GetOutIcon,
                action = Undock,
            };

            Command_Toggle toggle_autoRepair = new()
            {
                icon = Resources.WG_AutoRepair,
                defaultLabel = "WG_AutoRepair".Translate(),
                defaultDesc = "WG_AutoRepair_Desc".Translate(),
                isActive = () => autoRepair,
                toggleAction = ToggleAutoRepair,
            };
            yield return toggle_autoRepair;

            foreach (Gizmo gizmo in GetSeparationGizmos())
            {
                yield return gizmo;
            }
        }

        [SyncMethod]
        private void ToggleAutoRepair()
        {
            autoRepair = !autoRepair;
        }

        private IEnumerable<Gizmo> GetCapabilityGizmos()
        {
            if (!HasGearCore || !Faction.IsPlayer) yield break;
            foreach (CapabilityWorker w in PreviewCapabilities.Workers)
            {
                foreach (Gizmo g in w.GetGantryGizmos(this, PreviewCapabilities))
                {
                    yield return g;
                }
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new(base.GetInspectString());
            string features = Ext.FeatureLabels().ToCommaList();
            if (!features.NullOrEmpty())
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append("MF_BayFeatures".Translate(features));
            }
            Pawn pilot = DockedPilot;
            if (pilot != null)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append("MF_DockedPilot".Translate(pilot.LabelShort));
            }
            AppendSeparationInspect(sb);
            if (HasGearCore && PreviewCapabilities.Any)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append("MF_Capabilities".Translate() + ": " + PreviewCapabilities.Defs.Select(d => d.LabelCap.Resolve()).ToCommaList());
            }
            AppendAssistInspect(sb);
            AppendCaptureInspect(sb);
            AppendUnmannedInspect(sb);
            return sb.ToString();
        }

        private void ExposeDocking()
        {
            Pawn saved = Scribe.mode == LoadSaveMode.Saving ? DockedPilot : dockedPilot;
            Scribe_References.Look(ref saved, "dockedPilot");
            if (Scribe.mode != LoadSaveMode.Saving) dockedPilot = saved;
            ExposeSeparation();
            ExposeDockedSwap();
        }
    }
}
