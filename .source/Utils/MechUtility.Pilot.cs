using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace Exosuit
{
    public class EjectOptions
    {
        // false：由呼叫端安置驾驶员（例如残骸收容）
        public bool placePilot = true;
        // 弹出时的钝击伤害
        public float ejectDamage = 0f;
        // 弹出后施加的状态（例如强制分离的后遗症）
        public HediffDef applyHediff = null;
    }

    // 驾驶员相关的统一入口：下机判定（§2.3）、登机时间（§2.6）、彈出流程（§2.7）
    public static partial class MechUtility
    {
        public const float DefaultBoardingTicks = 200f;

        #region 下机与登机判定

        // 所有下机入口共用的判定：依序询问每个能力 worker（旧字段 CanGearOff=false 已转成永久锁定能力）
        public static AcceptanceReport CanGearOff(this Pawn pilot)
        {
            // 无人机里没有人，永久锁定等限制不适用
            if (pilot == null || DroneUtility.IsDrone(pilot) || !pilot.TryGetExosuitCore(out Exosuit_Core core)) return true;
            CapabilitySet set = core.Capabilities;
            foreach (CapabilityWorker w in set.Workers)
            {
                AcceptanceReport r = w.CanGearDown(pilot, set);
                if (!r) return r;
            }
            return true;
        }

        // 龙门架上的机体是否允许这个驾驶员登机（能力层面的检查）
        public static AcceptanceReport CanGearUpCapabilities(Pawn pilot, Building_MaintenanceBay bay)
        {
            if (pilot == null || bay == null) return false;
            CapabilitySet set = bay.PreviewCapabilities;
            foreach (CapabilityWorker w in set.Workers)
            {
                AcceptanceReport r = w.CanGearUp(pilot, bay, set);
                if (!r) return r;
            }
            return true;
        }

        // 核心对驾驶员的要求：成年、体型、驾驶服、义体
        public static AcceptanceReport MeetsPilotRequirements(Pawn pawn, Exosuit_Core core)
        {
            string name = pawn.Name?.ToString() ?? pawn.LabelShort;
            ExosuitExt ext = core?.Extesnsion;
            if ((ext?.RequireAdult ?? true) && !pawn.DevelopmentalStage.Adult()) return "WG_TooYoungToPilot".Translate(name);
            if (pawn.BodySize > (ext?.BodySizeCap ?? 1.25f)) return "WG_TooBigForPilot".Translate(name);
            if (ext == null) return true;
            if (ext.RequiredApparelTag != null && !pawn.apparel.WornApparel.Any(p => p.def.apparel.tags.Contains(ext.RequiredApparelTag)))
            {
                return "WG_RequirePilotSuit".Translate(name);
            }
            if (ext.RequiredHediff != null && !pawn.health.hediffSet.HasHediff(ext.RequiredHediff)) return "WG_RequireBionic".Translate(name);
            return true;
        }

        public static bool AllowsAutoBoarding(Pawn pilot, Building_MaintenanceBay bay)
        {
            CapabilitySet set = bay?.PreviewCapabilities ?? CapabilitySet.Empty;
            foreach (CapabilityWorker w in set.Workers)
            {
                if (!w.AllowsAutoBoarding(pilot, set)) return false;
            }
            return true;
        }

        // 自动下机（时间表切换等）：能下机，而且没有能力反对。离开机体就倒地的驾驶员会留在机体里
        public static bool AllowsAutoGearOff(this Pawn pilot)
        {
            if (!pilot.CanGearOff()) return false;
            CapabilitySet set = pilot.Capabilities();
            foreach (CapabilityWorker w in set.Workers)
            {
                if (!w.AllowsAutoGearDown(pilot, set)) return false;
            }
            return true;
        }

        // 玩家下令下机：会有后果时先确认（例如离开机体就倒地）
        public static void ConfirmGearOffThen(Pawn pilot, Action start)
        {
            string text = GearOffWarningText(pilot);
            if (text.NullOrEmpty())
            {
                start();
                return;
            }
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, start, destructive: true));
        }

        public static string GearOffWarningText(Pawn pilot)
        {
            CapabilitySet set = pilot.Capabilities();
            List<string> lines = null;
            foreach (CapabilityWorker w in set.Workers)
            {
                string text = w.GearDownWarningText(pilot, set);
                if (!text.NullOrEmpty()) (lines ??= []).Add(text);
            }
            return lines == null ? null : string.Join("\n\n", lines);
        }

        // 手动登机前需要玩家确认的说明（例如永久锁定）；不需要确认时返回 null
        public static string BoardingConfirmationText(Pawn pilot, Building_MaintenanceBay bay)
        {
            return BoardingConfirmationText(pilot, bay?.PreviewCapabilities);
        }

        public static string BoardingConfirmationText(Pawn pilot, CapabilitySet set)
        {
            set ??= CapabilitySet.Empty;
            List<string> lines = null;
            foreach (CapabilityWorker w in set.Workers)
            {
                string text = w.BoardingConfirmationText(pilot, set);
                if (text.NullOrEmpty()) continue;
                (lines ??= []).Add(text);
            }
            return lines == null ? null : string.Join("\n\n", lines);
        }

        // 手动登机：需要确认时先跳出确认视窗，确认后才执行 start
        public static void ConfirmBoardingThen(Pawn pilot, Building_MaintenanceBay bay, Action start)
        {
            ConfirmBoardingThen(pilot, bay?.PreviewCapabilities, start);
        }

        public static void ConfirmBoardingThen(Pawn pilot, CapabilitySet set, Action start)
        {
            string text = BoardingConfirmationText(pilot, set);
            if (text.NullOrEmpty())
            {
                start();
                return;
            }
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, start, destructive: true));
        }

        #endregion

        #region 登机时间

        // 统一的登机／下机时间（tick）。没有设定任何倍率时，结果与旧公式 200 + 200 × (1 − 工作速度) 完全相同。
        // operatorPawn：实际动手的人（协助登机时是搬运者），没填就是驾驶员自己
        public static int GetBoardingTicks(Pawn pilot, Exosuit_Core core, BoardingContext context, Building_MaintenanceBay bay = null, Pawn operatorPawn = null)
        {
            float baseTicks = core != null ? core.GetStatValue(StatDefof.MF_BoardingTicks) : DefaultBoardingTicks;
            float ticks = baseTicks;

            if (bay != null)
            {
                if (bay.Ext.boardingTimeFactor is float factor)
                {
                    ticks = baseTicks * factor;
                }
                else
                {
                    // 保留旧公式的运算顺序，确保浮点结果逐 tick 相同
                    ticks = baseTicks + baseTicks * (1f - bay.GetStatValue(StatDefOf.WorkTableWorkSpeedFactor));
                }
            }

            CapabilitySet set = core?.Capabilities ?? CapabilitySet.Empty;
            foreach (CapabilityWorker w in set.Workers)
            {
                ticks *= w.BoardingTimeFactor(pilot, context, set);
            }

            operatorPawn ??= pilot;
            if (operatorPawn != null)
            {
                float speed = operatorPawn.GetStatValue(StatDefof.MF_PilotBoardingSpeed);
                if (speed > 0f && speed != 1f) ticks /= speed;
            }

            return Math.Max(1, (int)ticks);
        }

        #endregion

        #region 驾驶员彈出

        // 把驾驶员和机体分开（核心瘫痪、强制分离、击毁、AI 接管）。
        // moduleDestination 决定每个模块（穿戴形态）的去向；为 null 时转成物品掉在驾驶员旁边。
        // 被能力拦下（例如永久锁定遇到非强制分离）时返回 false，什么都不做。
        public static bool EjectPilot(Pawn pilot, EjectReason reason, Action<Apparel> moduleDestination = null, EjectOptions options = null)
        {
            options ??= new EjectOptions();
            if (pilot?.apparel == null || !pilot.TryGetExosuitCore(out Exosuit_Core core)) return false;

            // 1. 权限
            CapabilitySet set = core.Capabilities.Copy();
            bool drone = DroneUtility.IsDrone(pilot);
            foreach (CapabilityWorker w in set.Workers)
            {
                if (!drone && !w.AllowsEject(pilot, reason, set)) return false;
            }

            Map map = pilot.MapHeld;
            IntVec3 pos = pilot.PositionHeld;

            // 2. 武器 + 3. 模块
            List<Apparel> removed = RemoveExosuitAndModuleWeapons(pilot);
            foreach (Apparel a in removed)
            {
                if (moduleDestination != null)
                {
                    moduleDestination(a);
                    continue;
                }
                // 完全损坏的模块没有物品形态，按原地拆解的比例回收
                if (map == null) continue;
                MechUtility.PlaceAll(ConvertOrSalvage(a, InPlaceSalvageFactor), pos, map, "ejecting " + pilot);
            }
            WeaponDropCheck(pilot);

            // 4. 落点：所在格不能站时，移到半径 2 内第一个可站立的格子
            if (options.placePilot && pilot.Spawned && !pilot.Position.Standable(pilot.Map))
            {
                foreach (IntVec3 c in GenRadial.RadialCellsAround(pilot.Position, 2f, false))
                {
                    if (c.InBounds(pilot.Map) && c.Standable(pilot.Map))
                    {
                        pilot.Position = c;
                        pilot.Notify_Teleported(endCurrentJob: false);
                        break;
                    }
                }
            }

            // 5. 伤害与状态
            if (options.ejectDamage > 0f && !pilot.Dead)
            {
                pilot.TakeDamage(new DamageInfo(DamageDefOf.Blunt, options.ejectDamage));
            }
            if (options.applyHediff != null && !pilot.Dead)
            {
                pilot.health.AddHediff(options.applyHediff);
            }
            if (!pilot.Dead)
            {
                pilot.health.capacities.Notify_CapacityLevelsDirty();
                // 残骸里的驾驶员没有生成在地图上，不在这里判定倒地
                if (pilot.Spawned) pilot.health.CheckForStateChange(null, null);
            }

            // 6. 事件
            ExosuitEvents.NotifyPilotEjected(pilot, reason);
            ExosuitEvents.NotifyGearedDown(pilot, core, removed, set, reason == EjectReason.ForcedSeparation ? GearContext.ForcedSeparation : GearContext.Ejected);
            return true;
        }

        // 脱下全部模块；驾驶员手上拿的模块武器一并卸下（同 Building_MaintenanceBay.GearDown）
        public static List<Apparel> RemoveExosuitAndModuleWeapons(Pawn pilot)
        {
            bool equippedModuleWeapon = pilot.equipment?.Primary?.TryGetComp<CompApparelForcedWeapon>(out _) ?? false;
            List<Apparel> removed = pilot.RemoveExosuit();
            if (equippedModuleWeapon)
            {
                foreach (Apparel a in removed)
                {
                    if (a.TryGetComp<CompModuleWeapon>(out var moduleWeapon) && pilot.equipment.Primary == moduleWeapon.Weapon)
                    {
                        pilot.equipment.Remove(moduleWeapon.Weapon);
                    }
                }
            }
            foreach (Apparel a in removed)
            {
                if (a.TryGetComp(out CompWeaponRack rack)) rack.Notify_SuitRemoved(pilot);
            }
            return removed;
        }

        #endregion
    }
}
