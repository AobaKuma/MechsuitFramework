using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.API;
using RimWorld;
using RimWorld.Planet;
using RimWorld.Utility;
using Verse;
using Verse.AI;

namespace Exosuit
{
    // 无人机的返航门槛与守备范围。没有设定的项目用模组设定的默认值。
    // 无人机返航后就不存在了，所以龙门架也存一份，下次出击沿用。
    public class DroneConfig : IExposable
    {
        public float? returnStructure;
        public float? returnFuel;
        public bool? returnOutOfAmmo;
        public float? guardRadius;

        public float ReturnStructure => returnStructure ?? ExosuitSettings.Instance.droneReturnStructure;
        public float ReturnFuel => returnFuel ?? ExosuitSettings.Instance.droneReturnFuel;
        public bool ReturnOutOfAmmo => returnOutOfAmmo ?? ExosuitSettings.Instance.droneReturnOutOfAmmo;
        public float GuardRadius => guardRadius ?? ExosuitSettings.Instance.droneGuardRadius;

        public void CopyFrom(DroneConfig other)
        {
            returnStructure = other?.returnStructure;
            returnFuel = other?.returnFuel;
            returnOutOfAmmo = other?.returnOutOfAmmo;
            guardRadius = other?.guardRadius;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref returnStructure, "returnStructure");
            Scribe_Values.Look(ref returnFuel, "returnFuel");
            Scribe_Values.Look(ref returnOutOfAmmo, "returnOutOfAmmo");
            Scribe_Values.Look(ref guardRadius, "guardRadius");
        }
    }

    public enum DroneReturnReason
    {
        None,
        Recalled,
        Structure,
        Fuel,
        Ammo,
        ThreatOver,
    }

    // 无人机（§6.2）：生成、模块搬移、丢弃、母港与返航判定
    public static class DroneUtility
    {
        public static bool IsDrone(Pawn pawn) => pawn != null && pawn.def == ThingDefOf.MF_ExosuitDrone;

        public static bool IsDrone(Pawn pawn, out CompExosuitDrone comp)
        {
            comp = IsDrone(pawn) ? pawn.GetComp<CompExosuitDrone>() : null;
            return comp != null;
        }

        public static List<Apparel> ModulesOf(Pawn pawn) => [.. pawn.apparel.WornApparel.Where(a => a.IsModule())];

        #region 弹药判定

        // 其他战斗系统（CE）在这里补上弹药状态，参数是模块和它的武器（炮塔模块没有武器）：true = 打空，false = 还有，null = 不归它管
        public static readonly List<Func<Apparel, ThingWithComps, bool?>> AmmoCheckers = [];

        // 所有会消耗弹药的武器模块都打空了。有不消耗弹药的远程武器时永远不算打空；近战武器不计。
        public static bool OutOfAmmo(IEnumerable<Apparel> modules)
        {
            bool any = false;
            foreach (Apparel a in modules)
            {
                if (a.IsWreckedModule()) continue;
                ThingWithComps weapon = WeaponOf(a);
                bool turret = a.TryGetComp<Mechsuit.CompTurretGun>() != null;
                if (!turret && (weapon == null || !weapon.def.IsRangedWeapon)) continue;

                bool? empty = null;
                foreach (Func<Apparel, ThingWithComps, bool?> checker in AmmoCheckers)
                {
                    empty = checker(a, weapon);
                    if (empty != null) break;
                }
                if (empty == null)
                {
                    foreach (ThingComp c in a.AllComps)
                    {
                        if (c is CompFuelCell || c is not IReloadableComp { MaxCharges: > 0 } r) continue;
                        empty = r.RemainingCharges <= 0 && (empty ?? true);
                    }
                }
                if (empty != true) return false;
                any = true;
            }
            return any;
        }

        // 模块附带的武器，或武器架上的武器（包括穿戴者正拿着的）
        private static ThingWithComps WeaponOf(Apparel module)
        {
            if (module.TryGetComp(out CompModuleWeapon w)) return w.Weapon;
            if (!module.TryGetComp(out CompWeaponRack rack)) return null;
            if (rack.Stored != null) return rack.Stored;
            ThingWithComps held = module.Wearer?.equipment?.Primary;
            return rack.Accepts(held) ? held : null;
        }

        #endregion

        #region 返航门槛

        public static DroneReturnReason NeedsReturn(Exosuit_Core core, List<Apparel> modules, DroneConfig config)
        {
            if (core == null) return DroneReturnReason.None;
            if (core.HPPercent < config.ReturnStructure) return DroneReturnReason.Structure;
            float fuel = 0f, capacity = 0f;
            foreach (Apparel a in modules)
            {
                if (!a.TryGetComp(out CompFuelCell cell)) continue;
                fuel += cell.Fuel;
                capacity += cell.Props.fuelCapacity;
            }
            if (capacity > 0f && fuel / capacity < config.ReturnFuel) return DroneReturnReason.Fuel;
            if (config.ReturnOutOfAmmo && OutOfAmmo(modules)) return DroneReturnReason.Ammo;
            return DroneReturnReason.None;
        }

        // 能力要求燃料电池而机体上没有
        public static bool MissingFuelCell(CapabilitySet set, List<Apparel> modules)
        {
            return CapabilityWorker_Unmanned.PropsOf(set).requiresFuel
                && !modules.Any(a => !a.IsWreckedModule() && a.TryGetComp<CompFuelCell>() != null);
        }

        #endregion

        #region 生成与丢弃

        public static Pawn MakeDrone(Faction faction, Exosuit_Core core)
        {
            Pawn pawn = (Pawn)ThingMaker.MakeThing(ThingDefOf.MF_ExosuitDrone);
            pawn.kindDef = DroneKindDefOf.MF_ExosuitDrone;
            pawn.SetFactionDirect(faction);
            pawn.gender = Gender.None;
            pawn.Name = new NameSingle(core.LabelNoParenthesisCap);
            PawnComponentsUtility.CreateInitialComponents(pawn);
            return pawn;
        }

        // 放上模块：直接放进容器并锁定。不走 Wear()，它会因为种族、体型不符而静默返回。
        private static void PutModulesOn(Pawn drone, List<Apparel> modules)
        {
            foreach (Apparel a in modules)
            {
                if (!drone.apparel.GetDirectlyHeldThings().TryAddOrTransfer(a, false) || a.Wearer != drone)
                {
                    Log.Error($"[Exosuit] {drone} could not take module {a}; dropping it.");
                    MechUtility.PlaceAll(MechUtility.ConvertOrSalvage(a, 1f), drone.PositionHeld, drone.MapHeld, "launching " + drone);
                    continue;
                }
                if (!drone.apparel.IsLocked(a)) drone.apparel.Lock(a);
            }
        }

        // 无人机没有自己的武器，出击时拿出模块武器；没有模块武器时由武器架自己拿出来
        private static void EquipWeapon(Pawn drone, bool preferMelee)
        {
            if (drone.equipment == null || drone.equipment.Primary != null) return;
            CompModuleWeapon best = null;
            foreach (Apparel a in drone.apparel.WornApparel)
            {
                if (a.IsWreckedModule() || !a.TryGetComp(out CompModuleWeapon c) || c.Weapon == null) continue;
                if (best == null || (c.Weapon.def.IsMeleeWeapon == preferMelee && best.Weapon.def.IsMeleeWeapon != preferMelee)) best = c;
            }
            if (best != null) MechUtility.EquipModuleWeapon(drone, best);
        }

        // 无人机已经在地图上：装上模块、拿出武器、通知
        public static void FinishLaunch(Pawn drone, Exosuit_Core core, List<Apparel> modules, bool preferMelee)
        {
            PutModulesOn(drone, modules);
            core.Notify_Equipped(drone);
            core.ModuleRecache();
            EquipWeapon(drone, preferMelee);
            ExosuitEvents.NotifyGearedUp(drone, core, GearContext.ToDrone);
            drone.Drawer.renderer.SetAllGraphicsDirty();
        }

        // 丢弃空的无人机。身上剩下的东西（正常流程不会有）先放到地上，绝不跟着消失。
        // 无人机已经不在地图上时用 dropAt / dropMap 当落点。
        public static void Discard(Pawn drone, IntVec3? dropAt = null, Map dropMap = null)
        {
            if (drone == null || drone.Destroyed || drone.Discarded) return;
            Map map = drone.MapHeld ?? dropMap;
            IntVec3 pos = drone.MapHeld != null ? drone.PositionHeld : dropAt ?? IntVec3.Invalid;
            if (IsDrone(drone, out CompExosuitDrone comp)) comp.SetHome(null);

            List<Thing> left = [];
            if (drone.apparel != null) left.AddRange(drone.apparel.WornApparel);
            if (drone.equipment != null) left.AddRange(drone.equipment.AllEquipmentListForReading);
            if (drone.inventory != null) left.AddRange(drone.inventory.innerContainer);
            if (drone.carryTracker?.CarriedThing is Thing carried) left.Add(carried);
            foreach (Thing t in left)
            {
                t.holdingOwner?.Remove(t);
                if (map == null || !pos.IsValid)
                {
                    Log.Warning($"[Exosuit] {t} was still on {drone} when it was discarded with no map to drop it on.");
                    continue;
                }
                if (t is Apparel a && a.IsModule())
                {
                    MechUtility.PlaceAll(MechUtility.ConvertOrSalvage(a, 1f), pos, map, "discarding " + drone);
                }
                else
                {
                    GenPlace.TryPlaceThing(t, pos, map, ThingPlaceMode.Near);
                }
            }

            if (drone.Spawned) drone.DeSpawnOrDeselect();
            drone.holdingOwner?.Remove(drone);
            if (Find.WorldPawns.Contains(drone)) Find.WorldPawns.RemovePawn(drone);
            // 战斗记录或故事还提到它时不能马上丢弃，交给原版的世界角色清理（同死去的动物与机械族）
            Find.WorldPawns.PassToWorld(drone, IsReferenced(drone) ? PawnDiscardDecideMode.Decide : PawnDiscardDecideMode.Discard);
            Find.ColonistBar?.MarkColonistsDirty();
        }

        private static bool IsReferenced(Pawn pawn)
        {
            return Find.BattleLog.AnyEntryConcerns(pawn) || Find.PlayLog.AnyEntryConcerns(pawn)
                || Find.TaleManager.AllTalesListForReading.Any(t => t.Concerns(pawn));
        }

        #endregion

        #region 母港

        public static bool CanBeHome(Building_MaintenanceBay bay, Pawn drone, bool needReach = true)
        {
            if (bay == null || !bay.Spawned || bay.Map != drone.MapHeld || bay.Faction != drone.Faction || !bay.Ext.CanDeployUnmanned) return false;
            if (bay.ReservedDrone == drone) return true;
            if (bay.IsOccupied || bay.HackLocked || bay.HasPendingModuleWork()) return false;
            return !needReach || drone.CanReach(bay, PathEndMode.InteractionCell, Danger.Deadly);
        }

        // 最近的空龙门架；没有指派驾驶员的优先，免得占走别人机体的位置
        public static Building_MaintenanceBay FindHome(Pawn drone)
        {
            if (!drone.Spawned) return null;
            return drone.Map.GetMapBays().Where(b => CanBeHome(b, drone))
                .OrderBy(b => b.AssignedPilot != null ? 1 : 0)
                .ThenBy(b => b.Position.DistanceToSquared(drone.Position)).FirstOrDefault();
        }

        #endregion

        #region 登上无人机

        public static AcceptanceReport CanBoard(Pawn pilot, Pawn drone)
        {
            if (pilot?.apparel == null || !pilot.Spawned || !IsDrone(drone) || !drone.Spawned || drone.Map != pilot.Map) return false;
            if (!drone.TryGetExosuitCore(out Exosuit_Core core)) return false;
            if (!pilot.RaceProps.Humanlike || pilot.IsQuestLodger() || pilot.IsSubhuman || !(pilot.IsColonist || pilot.IsSlaveOfColony))
            {
                return "PawnNotQualified".Translate(pilot.LabelShort).CapitalizeFirst();
            }
            if (pilot.PawnWearingExosuitCore()) return "WG_Disabled_AlreadyHasCoreFrame".Translate(pilot.LabelShort).CapitalizeFirst();
            AcceptanceReport requirements = MechUtility.MeetsPilotRequirements(pilot, core);
            if (!requirements) return requirements;
            List<Apparel> modules = ModulesOf(drone);
            AcceptanceReport wear = Building_MaintenanceBay.CanWearModules(pilot, modules, CapabilityWorker_MobilityAssist.Provides(core.Capabilities));
            if (!wear) return wear;
            if (!Building_MaintenanceBay.CanGear(pilot, modules, out _)) return "WG_ApparelLayerTaken".Translate(pilot.LabelShort);
            return true;
        }

        [SyncMethod]
        public static void OrderBoard(Pawn pilot, Pawn drone)
        {
            if (!CanBoard(pilot, drone)) return;
            pilot.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.MF_BoardDrone, drone), JobTag.Misc);
        }

        // 驾驶员接手无人机：模块搬过去，无人机丢弃，母港释放
        public static bool Board(Pawn pilot, Pawn drone)
        {
            AcceptanceReport report = CanBoard(pilot, drone);
            if (!report)
            {
                if (!report.Reason.NullOrEmpty()) Messages.Message(report.Reason, pilot, MessageTypeDefOf.RejectInput, false);
                return false;
            }
            drone.TryGetExosuitCore(out Exosuit_Core core);
            bool assisted = CapabilityWorker_MobilityAssist.Provides(core.Capabilities);
            List<Apparel> modules = MechUtility.RemoveExosuitAndModuleWeapons(drone);
            foreach (Apparel a in modules)
            {
                MobilityAssistUtility.WearModule(pilot, a, assisted);
                if (a.Wearer == pilot) continue;

                // 预检之外的限制（其他模组的补丁）把 Wear 拦下了：整套还给无人机
                Log.Warning($"[Exosuit] {pilot} could not wear {a} from {drone}; giving the whole suit back.");
                pilot.RemoveExosuit();
                FinishLaunch(drone, core, modules, false);
                Messages.Message("WG_CannotWearModule".Translate(pilot.LabelShort, a.LabelNoParenthesisCap), pilot, MessageTypeDefOf.RejectInput, false);
                return false;
            }
            core.Notify_Equipped(pilot);
            core.ModuleRecache();
            Discard(drone);
            ExosuitEvents.NotifyGearedUp(pilot, core, GearContext.Field);
            return true;
        }

        #endregion

        #region 下机并交给 AI

        public static AcceptanceReport CanHandOver(Pawn pilot)
        {
            if (pilot == null || !pilot.Spawned || pilot.Downed || IsDrone(pilot) || !pilot.TryGetExosuitCore(out Exosuit_Core core)) return false;
            CapabilitySet set = core.Capabilities;
            if (!CapabilityWorker_Unmanned.Provides(set)) return "MF_Unmanned_NotSupported".Translate();
            if (!set.Has(CapabilityDefOf.MF_Cap_FieldBoarding)) return "MF_FieldDismount_NotSupported".Translate();
            // 无人机不能加入远行队，离开地图时会被留下
            if (!pilot.Map.IsPlayerHome) return "MF_Unmanned_HomeMapOnly".Translate();
            AcceptanceReport gearOff = pilot.CanGearOff();
            if (!gearOff) return gearOff;
            if (MissingFuelCell(set, ModulesOf(pilot))) return "MF_Unmanned_NeedsFuelCell".Translate();
            return true;
        }

        [SyncMethod]
        public static void OrderHandOver(Pawn pilot)
        {
            if (!CanHandOver(pilot)) return;
            pilot.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.MF_HandOverToAI, pilot), JobTag.Misc);
        }

        // 模块搬到新的无人机上，在原地守备；驾驶员站到旁边
        public static Pawn HandOver(Pawn pilot)
        {
            if (!CanHandOver(pilot)) return null;
            pilot.TryGetExosuitCore(out Exosuit_Core core);
            Map map = pilot.Map;
            IntVec3 pos = pilot.Position;
            CapabilitySet set = core.Capabilities.Copy();

            Pawn drone = MakeDrone(pilot.Faction, core);
            List<Apparel> modules = MechUtility.RemoveExosuitAndModuleWeapons(pilot);
            MechUtility.WeaponDropCheck(pilot);
            foreach (IntVec3 c in GenRadial.RadialCellsAround(pos, 2.9f, false))
            {
                if (!c.InBounds(map) || !c.Standable(map) || c.GetFirstPawn(map) != null || !pilot.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                pilot.Position = c;
                pilot.Notify_Teleported(endCurrentJob: false);
                break;
            }
            GenSpawn.Spawn(drone, pos, map, pilot.Rotation);
            FinishLaunch(drone, core, modules, false);
            if (IsDrone(drone, out CompExosuitDrone comp)) comp.GuardHere();
            ExosuitEvents.NotifyGearedDown(pilot, core, modules, set, GearContext.ToDrone);
            return drone;
        }

        #endregion
    }

    [DefOf]
    public static class DroneKindDefOf
    {
        static DroneKindDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(DroneKindDefOf));
        }

        public static PawnKindDef MF_ExosuitDrone;
    }
}
