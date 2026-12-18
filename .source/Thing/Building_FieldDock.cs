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
    // 停在野外的机体（§3）：由「原地下机」生成，不能建造；重新登机后消失。
    // 建筑本身不记耐久，受到的伤害全部算在机体的结构值上。
    public class Building_FieldDock : Building_MaintenanceBay, IAttackTarget
    {
        // 这个距离内有自己人就视为有人看守
        public const float GuardRadius = 8f;
        // 敌人附近还有其他目标时，不会特地去打停放的机体
        private const float OtherTargetRadius = 30f;

        private bool locked;
        private float lockHackDone;
        // 正在变成残骸／瘫痪机体或被开走，不再转发伤害
        private bool resolving;

        public override GearContext GearContextHere => GearContext.Field;
        public override BoardingContext BoardingContextHere => BoardingContext.Field;

        public float CoverPercent => Core?.Extesnsion?.fieldDockFillPercent ?? def.fillPercent;

        #region 上锁与夺取

        // 上锁后敌人要先破解才能登机
        public bool Locked => locked;

        [SyncMethod]
        public void SetLocked(bool value)
        {
            locked = value;
            lockHackDone = 0f;
        }

        // 破解时间 = 一般登机时间 × 设定倍率
        public int LockHackTicks(Pawn hacker)
        {
            return Mathf.Max(1, Mathf.RoundToInt(MechUtility.GetBoardingTicks(hacker, Core, BoardingContext.Hack, this) * ExosuitSettings.Instance.lockHackMultiplier));
        }

        public float LockHackProgress(Pawn hacker) => Mathf.Clamp01(lockHackDone / LockHackTicks(hacker));

        // 进度留在停机体上：换一个人来也会接着破解
        public void AddLockHackWork(float ticks, Pawn hacker)
        {
            if (!locked) return;
            lockHackDone += ticks;
            if (lockHackDone < LockHackTicks(hacker)) return;
            SetLocked(false);
            if (Faction == Faction.OfPlayer)
            {
                Messages.Message("MF_FieldDock_LockBroken".Translate(Label), this, MessageTypeDefOf.ThreatSmall);
            }
        }

        public bool IsGuarded
        {
            get
            {
                if (!Spawned || Faction == null) return false;
                foreach (Pawn p in Map.mapPawns.SpawnedPawnsInFaction(Faction))
                {
                    if (!p.Downed && !p.RaceProps.Animal && p.Position.InHorDistOf(Position, GuardRadius)) return true;
                }
                return false;
            }
        }

        // 敌人能不能登上这台机体：种族、体型等条件照常检查，只放宽派系
        public AcceptanceReport CanBeSeizedBy(Pawn pawn)
        {
            if (!Spawned || !HasGearCore || CoreWrecked) return false;
            if (pawn?.apparel == null || !pawn.RaceProps.Humanlike || !pawn.HostileTo(this)) return false;
            if (pawn.PawnWearingExosuitCore() || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return false;
            if (!CanGear(pawn, out _)) return false;
            AcceptanceReport wear = CanWearAllModules(pawn);
            if (!wear) return wear;
            AcceptanceReport pilot = MechUtility.MeetsPilotRequirements(pawn, Core);
            if (!pilot) return pilot;
            return MechUtility.CanGearUpCapabilities(pawn, this);
        }

        // 敌人登机开走
        public void SeizedBy(Pawn pawn)
        {
            if (locked || !CanBeSeizedBy(pawn)) return;
            Exosuit_Core core = Core;
            Faction owner = Faction;
            string label = core.LabelNoParenthesisCap;
            GearUp(pawn);
            if (core.Wearer != pawn || owner != Faction.OfPlayer) return;
            Find.LetterStack.ReceiveLetter("MF_FieldDock_Seized_Label".Translate(),
                "MF_FieldDock_Seized_Text".Translate(pawn.LabelShort, label, pawn.Faction?.Name ?? ""),
                LetterDefOf.NegativeEvent, pawn);
        }

        #endregion

        // 登机后停机体就没有用处了
        public override void GearUp(Pawn pawn)
        {
            Exosuit_Core core = Core;
            base.GearUp(pawn);
            if (core != null && core.Wearer == pawn && !Destroyed)
            {
                resolving = true;
                Destroy(DestroyMode.Vanish);
            }
        }

        #region 受伤

        public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            if (Core == null && !resolving)
            {
                base.PreApplyDamage(ref dinfo, out absorbed);
                return;
            }
            absorbed = true;
            if (resolving || !Spawned) return;
            int wreckedBefore = ComponentsCache.Count(c => c.Wrecked);
            Core.TakeParkedDamage(ref dinfo, this);
            // 有模块完全损坏：能力与槽位预览要更新
            if (!Destroyed && ComponentsCache.Count(c => c.Wrecked) != wreckedBefore) TryUpdateCache(true);
        }

        // 核心归零，准备换成残骸或瘫痪机体（由 Exosuit_Core 呼叫）
        public void BeginResolve() => resolving = true;

        #endregion

        #region IAttackTarget：敌人会攻击，但优先度低于人和炮塔

        Thing IAttackTarget.Thing => this;
        public LocalTargetInfo TargetCurrentlyAimingAt => LocalTargetInfo.Invalid;
        public float TargetPriorityFactor => 0.2f;

        public bool ThreatDisabled(IAttackTargetSearcher disabledFor)
        {
            if (!Spawned || !HasGearCore) return true;
            Thing searcher = disabledFor?.Thing;
            if (searcher == null) return false;
            if (searcher is Pawn { RaceProps.Animal: true }) return true;
            if (Faction == null || !searcher.Spawned) return false;
            if (searcher.Faction == null) return true;
            foreach (IAttackTarget target in Map.attackTargetsCache.TargetsHostileToFaction(searcher.Faction))
            {
                Thing t = target.Thing;
                // 路过的动物不算，否则一只宠物就能让机体免于被攻击
                if (t is Building_FieldDock or Pawn { RaceProps.Animal: true }) continue;
                if (t == searcher || !t.Spawned || !t.Position.InHorDistOf(searcher.Position, OtherTargetRadius)) continue;
                if (!target.ThreatDisabled(disabledFor)) return true;
            }
            return false;
        }

        #endregion

        #region 显示

        // 地上没有任何设施，只画机体本身
        public override void Print(SectionLayer layer) { }

        public override string GetInspectString()
        {
            StringBuilder sb = new(base.GetInspectString());
            void Line(string text)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(text);
            }
            if (Core is Exosuit_Core core)
            {
                Line("WG_StructurePoint".Translate() + ": " + core.Health.ToString("F0") + " / " + core.HealthMax.ToString("F0"));
            }
            if (locked) Line("MF_FieldDock_Locked_Inspect".Translate());
            return sb.ToString();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos()) yield return g;
            if (!HasGearCore || Faction != Faction.OfPlayer) yield break;
            yield return new Command_Toggle
            {
                defaultLabel = "MF_FieldDock_Lock".Translate(),
                defaultDesc = "MF_FieldDock_Lock_Desc".Translate(ExosuitSettings.Instance.lockHackMultiplier.ToString("0.#")),
                icon = locked ? Resources.GetSafetyIcon : Resources.GetSafetyIcon_Disabled,
                isActive = () => locked,
                toggleAction = () => SetLocked(!locked),
            };
        }

        #endregion

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref locked, "fieldLocked", false);
            Scribe_Values.Look(ref lockHackDone, "lockHackDone", 0f);
        }
    }

    public static class FieldDockUtility
    {
        private const float SearchRadius = 3f;

        public static CellRect RectAt(IntVec3 center) => CellRect.CenteredOn(center, 1);

        #region 落点

        // 以驾驶员为中心，半径 3 内第一个合法的 3×3 空地
        public static bool TryFindSpot(Pawn pilot, out IntVec3 center)
        {
            center = IntVec3.Invalid;
            Map map = pilot?.MapHeld;
            if (map == null) return false;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(pilot.PositionHeld, SearchRadius, true))
            {
                if (!SpotValid(c, map)) continue;
                if (c != pilot.PositionHeld && !pilot.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                center = c;
                return true;
            }
            return false;
        }

        private static bool SpotValid(IntVec3 center, Map map)
        {
            foreach (IntVec3 c in RectAt(center))
            {
                if (!c.InBounds(map) || c.Fogged(map) || !c.Standable(map) || c.GetEdifice(map) != null) return false;
                foreach (Thing t in c.GetThingList(map))
                {
                    if (t is Blueprint or Frame) return false;
                }
            }
            return true;
        }

        #endregion

        #region 原地下机

        public static AcceptanceReport CanDismount(Pawn pilot)
        {
            if (pilot == null || !pilot.Spawned || pilot.Downed) return false;
            CapabilitySet set = pilot.Capabilities();
            if (!set.Has(CapabilityDefOf.MF_Cap_FieldBoarding)) return "MF_FieldDismount_NotSupported".Translate();
            AcceptanceReport gearOff = pilot.CanGearOff();
            if (!gearOff) return gearOff;
            if (!TryFindSpot(pilot, out _)) return "MF_FieldDismount_NoSpace".Translate();
            return true;
        }

        [SyncMethod]
        public static void OrderDismount(Pawn pilot)
        {
            if (!CanDismount(pilot)) return;
            pilot.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.WG_GetOffInField, pilot), JobTag.Misc);
        }

        // 把机体停在原地：模块直接移到停机体上，不经过物品形态，耐久、弹药、燃料都不变
        public static Building_FieldDock Dismount(Pawn pilot)
        {
            if (!CanDismount(pilot) || !TryFindSpot(pilot, out IntVec3 center)) return null;
            Map map = pilot.Map;
            Building_FieldDock dock = (Building_FieldDock)ThingMaker.MakeThing(ThingDefOf.MF_Building_FieldDock);
            dock.SetFactionDirect(pilot.Faction);
            // 假人画成与龙门架相反的方向，这样机体会维持驾驶员原本的朝向
            GenSpawn.Spawn(dock, center, map, pilot.Rotation.Opposite, WipeMode.VanishOrMoveAside);
            dock.GearDown(pilot);
            if (!dock.HasGearCore)
            {
                dock.Destroy(DestroyMode.Vanish);
                return null;
            }
            dock.GetComp<CompAssignableToPawn_Parking>()?.TryAssignPawn(pilot);
            StepOut(pilot, dock);
            return dock;
        }

        // 驾驶员站到机体旁边
        private static void StepOut(Pawn pilot, Building_FieldDock dock)
        {
            Map map = pilot.Map;
            IntVec3 from = pilot.Position;
            CellRect outer = dock.OccupiedRect().ExpandedBy(1);
            List<IntVec3> cells = outer.EdgeCells.Where(c => c.InBounds(map) && c.Standable(map) && !outer.IsCorner(c)).ToList();
            if (cells.Count == 0) return;
            IntVec3 best = cells.OrderBy(c => c.GetFirstPawn(map) != null ? 1 : 0).ThenBy(c => c.DistanceToSquared(from)).First();
            pilot.Position = best;
            pilot.Notify_Teleported(endCurrentJob: false);
        }

        #endregion
    }
}
