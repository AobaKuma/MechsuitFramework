using System.Collections.Generic;
using System.Linq;
using System.Text;
using Multiplayer.API;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 无人出击与母港（§6.4）。出击期间龙门架保留给无人机：不能放其他机体，也不能指派驾驶员。
    public partial class Building_MaintenanceBay
    {
        private const int UnmannedInterval = 60;

        private Pawn reservedDrone;
        private bool alertDeploy;
        private bool autoRedeploy;
        private bool redeployPending;
        private DroneMode redeployMode;
        private Pawn redeployEscortee;
        private DroneConfig droneConfig = new();

        // 以这里为母港、正在出勤的无人机
        public Pawn ReservedDrone
        {
            get
            {
                if (reservedDrone == null || reservedDrone.Destroyed || reservedDrone.Dead) return null;
                return DroneUtility.IsDrone(reservedDrone, out CompExosuitDrone comp) && comp.HomeGantry == this ? reservedDrone : null;
            }
        }

        public void ReserveForDrone(Pawn drone) => reservedDrone = drone;

        public void ReleaseDrone(Pawn drone)
        {
            if (reservedDrone == drone) reservedDrone = null;
        }

        [SyncMethod]
        public void SetAlertDeploy(bool value) => alertDeploy = value;

        [SyncMethod]
        public void SetAutoRedeploy(bool value)
        {
            autoRedeploy = value;
            if (!value) redeployPending = false;
        }

        #region 出击

        public AcceptanceReport CanDeployUnmanned()
        {
            if (!Spawned || !HasGearCore) return "WG_BayHasNoCore".Translate();
            if (!CapabilityWorker_Unmanned.Provides(PreviewCapabilities)) return "MF_Unmanned_NotSupported".Translate();
            if (!Ext.CanDeployUnmanned) return "MF_Unmanned_BayNotSupported".Translate();
            if (GetComp<CompPowerTrader>() is CompPowerTrader power && !power.PowerOn) return "NoPower".Translate().CapitalizeFirst();
            if (HackLocked) return "MF_Bay_HackLocked".Translate();
            if (CoreWrecked) return "MF_Bay_CoreWrecked".Translate();
            if (pendingModuleWork.Count > 0) return "MF_Dock_PendingWork".Translate();
            if (DroneUtility.MissingFuelCell(PreviewCapabilities, DummyModules)) return "MF_Unmanned_NeedsFuelCell".Translate();
            return true;
        }

        [SyncMethod]
        public void OrderDeploy() => Deploy(DroneMode.Guard);

        public Pawn Deploy(DroneMode mode, Pawn escortee = null, bool alert = false)
        {
            AcceptanceReport report = CanDeployUnmanned();
            IntVec3 cell = InteractionCell;
            if (report && !cell.Standable(Map) && !CellFinder.TryFindRandomCellNear(cell, Map, 4, c => c.Standable(Map), out cell))
            {
                report = "MF_FieldDismount_NoSpace".Translate();
            }
            if (!report)
            {
                Messages.Message(report.Reason, this, MessageTypeDefOf.RejectInput, false);
                return null;
            }

            redeployPending = false;
            Exosuit_Core core = Core;
            List<Apparel> modules = DummyModules;
            Pawn drone = DroneUtility.MakeDrone(Faction, core);
            GenSpawn.Spawn(drone, cell, Map, Rotation.Opposite);
            DroneUtility.FinishLaunch(drone, core, modules, preferMeleeModuleWeapon);
            TryUpdateCache(true);
            if (DroneUtility.IsDrone(drone, out CompExosuitDrone comp))
            {
                comp.Config.CopyFrom(droneConfig);
                comp.NotifyDeployed(this, mode, escortee, alert);
            }
            return drone;
        }

        #endregion

        #region 返航

        // 无人机走到龙门架前：模块放回假人，无人机消失
        public void ReceiveDrone(Pawn drone)
        {
            if (!DroneUtility.IsDrone(drone, out CompExosuitDrone comp) || ReservedDrone != drone || HasGearCore) return;
            droneConfig.CopyFrom(comp.Config);
            // 只有需要整备而返航的才自动再出击，玩家召回的不会马上又跑出去
            bool worn = comp.ReturnReason is DroneReturnReason.Structure or DroneReturnReason.Fuel or DroneReturnReason.Ammo;
            redeployPending = autoRedeploy && worn;
            redeployMode = comp.MissionMode;
            redeployEscortee = comp.Escortee;
            GearDown(drone);
            TryUpdateCache(true);
        }

        #endregion

        #region 警戒与自动再出击

        public override void Tick()
        {
            base.Tick();
            if ((alertDeploy || redeployPending) && this.IsHashIntervalTick(UnmannedInterval)) TickUnmanned();
        }

        private bool MaintenanceDone => !NeedRepair && !NeedReload && !NeedClearAmmoBackpack && !HasPendingModuleWork();

        private void TickUnmanned()
        {
            // 等待再出击的机体被人开走了，不能换成之后停进来的另一具
            if (!HasGearCore) redeployPending = false;
            if (!Spawned || Faction != Faction.OfPlayer || !HasGearCore || !CanDeployUnmanned()) return;
            // 有人正要登机，不抢走机体
            if (Map.mapPawns.FreeColonistsSpawned.Any(p => p.CurJobDef == JobDefOf.WG_GetInWalkerCore && p.CurJob.targetA.Thing == this)) return;
            if (DroneUtility.NeedsReturn(Core, DummyModules, droneConfig) != DroneReturnReason.None) return;
            bool threat = alertDeploy && GenHostility.AnyHostileActiveThreatToPlayer(Map);
            if (redeployPending && (threat || MaintenanceDone))
            {
                Deploy(redeployMode, redeployEscortee);
                return;
            }
            if (threat && Deploy(DroneMode.Guard, alert: true) is Pawn drone)
            {
                Messages.Message("MF_Drone_AlertDeployed".Translate(drone.LabelShort), drone, MessageTypeDefOf.NeutralEvent, false);
            }
        }

        #endregion

        #region 显示

        private IEnumerable<Gizmo> GetUnmannedGizmos()
        {
            if (Faction != Faction.OfPlayer || this is Building_FieldDock) yield break;
            Pawn drone = ReservedDrone;
            bool capable = HasGearCore && CapabilityWorker_Unmanned.Provides(PreviewCapabilities);
            if (drone == null && !capable) yield break;

            if (capable)
            {
                Command_Action deploy = new()
                {
                    defaultLabel = "MF_Unmanned_Deploy".Translate(),
                    defaultDesc = "MF_Unmanned_Deploy_Desc".Translate(),
                    icon = Resources.GetOutIcon,
                    action = OrderDeploy,
                };
                AcceptanceReport report = CanDeployUnmanned();
                if (!report) deploy.Disable(report.Reason);
                yield return deploy;
            }
            if (!Ext.CanDeployUnmanned) yield break;

            if (DroneUtility.IsDrone(drone, out CompExosuitDrone comp))
            {
                Command_Action recall = new()
                {
                    defaultLabel = "MF_Drone_Recall".Translate(),
                    defaultDesc = "MF_Drone_Recall_Desc".Translate(),
                    icon = Resources.WG_GetInWalker,
                    action = comp.Recall,
                };
                if (comp.Mode == DroneMode.Return) recall.Disable("MF_DroneMode_Return".Translate());
                yield return recall;
                yield return new Command_Action
                {
                    defaultLabel = "MF_Drone_ForgetHome".Translate(),
                    defaultDesc = "MF_Drone_ForgetHome_Desc".Translate(drone.LabelShort),
                    icon = Resources.GetSafetyIcon_Disabled,
                    action = comp.ForgetHome,
                };
            }
            yield return new Command_Toggle
            {
                defaultLabel = "MF_Unmanned_AlertDeploy".Translate(),
                defaultDesc = "MF_Unmanned_AlertDeploy_Desc".Translate(),
                icon = alertDeploy ? Resources.GetSafetyIcon : Resources.GetSafetyIcon_Disabled,
                isActive = () => alertDeploy,
                toggleAction = () => SetAlertDeploy(!alertDeploy),
            };
            yield return new Command_Toggle
            {
                defaultLabel = "MF_Unmanned_AutoRedeploy".Translate(),
                defaultDesc = "MF_Unmanned_AutoRedeploy_Desc".Translate(),
                icon = Resources.WG_AutoRepair,
                isActive = () => autoRedeploy,
                toggleAction = () => SetAutoRedeploy(!autoRedeploy),
            };
        }

        private void AppendUnmannedInspect(StringBuilder sb)
        {
            string text = ReservedDrone is Pawn drone ? "MF_Unmanned_Away".Translate(drone.LabelShort).Resolve()
                : redeployPending && HasGearCore ? "MF_Unmanned_RedeployPending".Translate().Resolve() : null;
            if (text == null) return;
            if (sb.Length > 0) sb.AppendLine();
            sb.Append(text);
        }

        #endregion

        private void ExposeUnmanned()
        {
            Pawn saved = Scribe.mode == LoadSaveMode.Saving ? ReservedDrone : reservedDrone;
            Scribe_References.Look(ref saved, "reservedDrone");
            if (Scribe.mode != LoadSaveMode.Saving) reservedDrone = saved;
            Scribe_Values.Look(ref alertDeploy, "alertDeploy", false);
            Scribe_Values.Look(ref autoRedeploy, "autoRedeploy", false);
            Scribe_Values.Look(ref redeployPending, "redeployPending", false);
            Scribe_Values.Look(ref redeployMode, "redeployMode", DroneMode.Guard);
            Scribe_References.Look(ref redeployEscortee, "redeployEscortee");
            Scribe_Deep.Look(ref droneConfig, "droneConfig");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) droneConfig ??= new DroneConfig();
        }
    }
}
