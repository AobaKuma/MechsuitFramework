using System.Collections.Generic;
using System.Text;
using Multiplayer.API;
using RimWorld;
using Verse;
using Verse.AI;

namespace Exosuit
{
    public enum DroneMode
    {
        // 在据点周围交战
        Guard,
        // 跟着一名殖民者
        Escort,
        // 站在原地，只打射程内的敌人
        Standby,
        // 返回母港
        Return,
    }

    public class CompProperties_ExosuitDrone : CompProperties
    {
        public CompProperties_ExosuitDrone()
        {
            compClass = typeof(CompExosuitDrone);
        }
    }

    // 无人机的任务、母港和返航判定（§6.1、§6.4）。未征召时由思考树依模式行动。
    public class CompExosuitDrone : ThingComp
    {
        private const int CheckInterval = 60;

        private Building_MaintenanceBay homeGantry;
        private DroneMode mode = DroneMode.Guard;
        // 返航前的模式：自动再出击时沿用
        private DroneMode missionMode = DroneMode.Guard;
        private IntVec3 guardCenter = IntVec3.Invalid;
        private Pawn escortee;
        private DroneReturnReason returnReason;
        private DroneReturnReason warnedReason;
        private bool alertDeployed;
        private int lastThreatTick;
        private bool noHomeNotified;
        private Pawn boarder;
        private DroneConfig config = new();

        public Pawn Pawn => (Pawn)parent;
        public Building_MaintenanceBay HomeGantry => homeGantry;
        public DroneMode Mode => mode;
        public DroneMode MissionMode => missionMode;
        public Pawn Escortee => escortee;
        public DroneReturnReason ReturnReason => returnReason;
        public bool AlertDeployed => alertDeployed;
        public DroneConfig Config => config;
        public IntVec3 GuardCenter => guardCenter.IsValid ? guardCenter : Pawn.PositionHeld;
        public bool HomeValid => homeGantry != null && homeGantry.ReservedDrone == Pawn && DroneUtility.CanBeHome(homeGantry, Pawn, false);

        // 有人正走过来登机
        public bool AwaitingBoarding => boarder is { Spawned: true, Downed: false } && boarder.CurJobDef == JobDefOf.MF_BoardDrone
            && boarder.CurJob.targetA.Thing == parent;

        #region 命令

        public void SetHome(Building_MaintenanceBay bay)
        {
            if (homeGantry != null && homeGantry != bay) homeGantry.ReleaseDrone(Pawn);
            homeGantry = bay;
            if (bay == null) return;
            bay.ReserveForDrone(Pawn);
            noHomeNotified = false;
        }

        [SyncMethod]
        public void OrderSetHome(Building_MaintenanceBay bay)
        {
            if (!DroneUtility.CanBeHome(bay, Pawn)) return;
            SetHome(bay);
            if (mode == DroneMode.Return) Rethink();
        }

        // 解除母港：龙门架恢复可用，需要返航时再找
        [SyncMethod]
        public void ForgetHome() => SetHome(null);

        public void NotifyDeployed(Building_MaintenanceBay bay, DroneMode newMode, Pawn newEscortee, bool alert)
        {
            SetHome(bay);
            guardCenter = Pawn.Position;
            alertDeployed = alert;
            lastThreatTick = Find.TickManager.TicksGame;
            if (newMode == DroneMode.Escort && newEscortee is { Spawned: true }) Escort(newEscortee);
            else ChangeMode(newMode == DroneMode.Standby ? DroneMode.Standby : DroneMode.Guard);
        }

        [SyncMethod]
        public void GuardHere()
        {
            guardCenter = Pawn.Position;
            ChangeMode(DroneMode.Guard);
        }

        [SyncMethod]
        public void GuardHome()
        {
            if (homeGantry == null || !homeGantry.Spawned) return;
            guardCenter = homeGantry.InteractionCell;
            ChangeMode(DroneMode.Guard);
        }

        [SyncMethod]
        public void Standby() => ChangeMode(DroneMode.Standby);

        [SyncMethod]
        public void Escort(Pawn target)
        {
            if (target == null || target == Pawn) return;
            escortee = target;
            ChangeMode(DroneMode.Escort);
        }

        [SyncMethod]
        public void Recall() => BeginReturn(DroneReturnReason.Recalled);

        private void ChangeMode(DroneMode value)
        {
            mode = value;
            missionMode = value;
            returnReason = DroneReturnReason.None;
            Rethink();
        }

        public void BeginReturn(DroneReturnReason reason)
        {
            returnReason = reason;
            mode = DroneMode.Return;
            Rethink();
        }

        // 任务变了，重新决定要做的事；征召中不打断玩家的命令
        private void Rethink()
        {
            if (Pawn.Spawned && !Pawn.Drafted && Pawn.jobs?.curJob != null) Pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
        }

        public void Notify_BoardingOrdered(Pawn pilot)
        {
            boarder = pilot;
            if (!Pawn.Spawned) return;
            Pawn.pather?.StopDead();
            if (Pawn.jobs?.curJob != null) Pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
        }

        #endregion

        #region 定时判定

        public override void CompTick()
        {
            base.CompTick();
            Pawn pawn = Pawn;
            if (!pawn.Spawned || !pawn.IsHashIntervalTick(CheckInterval)) return;
            if (!pawn.TryGetExosuitCore(out Exosuit_Core core))
            {
                // 没有机体的无人机没有意义（例如核心被其他模组移除）
                DroneUtility.Discard(pawn);
                return;
            }
            if (pawn.Downed)
            {
                // 倒下的无人机没有人能救：当作核心瘫痪，机体可以拖回
                core.DisableFrame();
                return;
            }
            Check(core);
        }

        private void Check(Exosuit_Core core)
        {
            Pawn pawn = Pawn;
            bool drafted = pawn.Drafted;
            if (homeGantry != null && !HomeValid) SetHome(null);
            if (mode == DroneMode.Escort && (escortee == null || escortee.Dead || escortee.MapHeld != pawn.Map))
            {
                GuardHere();
            }

            DroneReturnReason reason = DroneUtility.NeedsReturn(core, DroneUtility.ModulesOf(pawn), config);
            if (reason == DroneReturnReason.None)
            {
                warnedReason = DroneReturnReason.None;
            }
            else if (warnedReason != reason && (drafted || mode != DroneMode.Return))
            {
                warnedReason = reason;
                Messages.Message((drafted ? "MF_Drone_ReturnWarning" : "MF_Drone_Returning").Translate(pawn.LabelShort, ("MF_DroneReason_" + reason).Translate()),
                    pawn, drafted ? MessageTypeDefOf.CautionInput : MessageTypeDefOf.NeutralEvent, false);
            }

            int now = Find.TickManager.TicksGame;
            // 征召期间暂停警戒出击的计时
            if (alertDeployed && (drafted || GenHostility.AnyHostileActiveThreatToPlayer(pawn.Map))) lastThreatTick = now;
            if (drafted) return;

            if (mode != DroneMode.Return)
            {
                if (reason != DroneReturnReason.None) BeginReturn(reason);
                else if (alertDeployed && now - lastThreatTick >= ExosuitSettings.Instance.droneAlertStandDownTicks) BeginReturn(DroneReturnReason.ThreatOver);
            }
            if (mode == DroneMode.Return) EnsureHome();
        }

        // 返航需要母港：失效时改用最近的空龙门架，找不到就原地待命并通知一次
        private void EnsureHome()
        {
            if (HomeValid) return;
            Building_MaintenanceBay bay = DroneUtility.FindHome(Pawn);
            SetHome(bay);
            if (bay != null)
            {
                Rethink();
                return;
            }
            if (noHomeNotified) return;
            noHomeNotified = true;
            Messages.Message("MF_Drone_NoHome".Translate(Pawn.LabelShort), Pawn, MessageTypeDefOf.NegativeEvent);
        }

        #endregion

        #region 显示

        public override string CompInspectStringExtra()
        {
            if (!Pawn.Spawned) return null;
            StringBuilder sb = new();
            string task = mode switch
            {
                DroneMode.Return => "MF_DroneMode_Return".Translate() + " (" + ("MF_DroneReason_" + returnReason).Translate() + ")",
                DroneMode.Escort => "MF_DroneMode_Escort_Of".Translate(escortee?.LabelShort ?? "?"),
                _ => ("MF_DroneMode_" + mode).Translate(),
            };
            sb.AppendLine("MF_Drone_Task".Translate(task));
            sb.Append("MF_Drone_Home".Translate(HomeValid ? homeGantry.LabelCap : "None".Translate().CapitalizeFirst().Resolve()));
            return sb.ToString();
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            if (!Pawn.Spawned) return;
            if (mode == DroneMode.Guard && config.GuardRadius < GenRadial.MaxRadialPatternRadius) GenDraw.DrawRadiusRing(GuardCenter, config.GuardRadius);
            if (HomeValid) GenDraw.DrawLineBetween(Pawn.DrawPos, homeGantry.DrawPos);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            Pawn pawn = Pawn;
            if (pawn.Faction != Faction.OfPlayer || !pawn.Spawned) yield break;

            yield return new Command_Action
            {
                defaultLabel = "MF_Drone_SetTask".Translate(),
                defaultDesc = "MF_Drone_SetTask_Desc".Translate(),
                icon = Resources.GetSafetyIcon,
                action = () => Find.WindowStack.Add(new FloatMenu(TaskOptions())),
            };
            Command_Action recall = new()
            {
                defaultLabel = "MF_Drone_Recall".Translate(),
                defaultDesc = "MF_Drone_Recall_Desc".Translate(),
                icon = Resources.WG_GetInWalker,
                action = Recall,
            };
            if (mode == DroneMode.Return) recall.Disable("MF_DroneMode_Return".Translate());
            yield return recall;
            yield return new Command_Target
            {
                defaultLabel = "MF_Drone_ChangeHome".Translate(),
                defaultDesc = "MF_Drone_ChangeHome_Desc".Translate(),
                icon = Resources.WG_GetInWalker,
                targetingParams = new TargetingParameters
                {
                    canTargetPawns = false,
                    canTargetBuildings = true,
                    mapObjectTargetsMustBeAutoAttackable = false,
                    validator = t => t.Thing is Building_MaintenanceBay bay && bay != homeGantry && DroneUtility.CanBeHome(bay, pawn),
                },
                action = t =>
                {
                    if (t.Thing is Building_MaintenanceBay bay) OrderSetHome(bay);
                },
            };
            yield return new Command_Action
            {
                defaultLabel = "MF_Drone_Config".Translate(),
                defaultDesc = "MF_Drone_Config_Desc".Translate(),
                icon = Resources.WG_AutoRepair,
                action = () => Find.WindowStack.Add(new Dialog_DroneConfig(this)),
            };
        }

        [SyncMethod]
        public void ApplyConfig(float? structure, float? fuel, bool? ammo, float? radius)
        {
            config.returnStructure = structure;
            config.returnFuel = fuel;
            config.returnOutOfAmmo = ammo;
            config.guardRadius = radius;
        }

        private List<FloatMenuOption> TaskOptions()
        {
            List<FloatMenuOption> options = [new("MF_DroneTask_GuardHere".Translate(), GuardHere)];
            if (HomeValid) options.Add(new("MF_DroneTask_GuardHome".Translate(), GuardHome));
            options.Add(new("MF_DroneTask_Escort".Translate(), () => Find.Targeter.BeginTargeting(new TargetingParameters
            {
                canTargetPawns = true,
                canTargetBuildings = false,
                validator = t => t.Thing is Pawn { IsColonist: true, Spawned: true },
            }, t => Escort(t.Pawn))));
            options.Add(new("MF_DroneTask_Standby".Translate(), Standby));
            return options;
        }

        #endregion

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_References.Look(ref homeGantry, "homeGantry");
            Scribe_Values.Look(ref mode, "droneMode", DroneMode.Guard);
            Scribe_Values.Look(ref missionMode, "missionMode", DroneMode.Guard);
            Scribe_Values.Look(ref guardCenter, "guardCenter", IntVec3.Invalid);
            Scribe_References.Look(ref escortee, "escortee");
            Scribe_Values.Look(ref returnReason, "returnReason", DroneReturnReason.None);
            Scribe_Values.Look(ref warnedReason, "warnedReason", DroneReturnReason.None);
            Scribe_Values.Look(ref alertDeployed, "alertDeployed", false);
            Scribe_Values.Look(ref lastThreatTick, "lastThreatTick", 0);
            Scribe_Values.Look(ref noHomeNotified, "noHomeNotified", false);
            Scribe_References.Look(ref boarder, "boarder");
            Scribe_Deep.Look(ref config, "droneConfig");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) config ??= new DroneConfig();
        }
    }
}
