// 当白昼倾坠之时
using System.Collections.Generic;
using System.Linq;
using Multiplayer.API;
using RimWorld;
using Verse;
using Verse.Sound;

namespace Exosuit
{
    // 武器架模块：存放驾驶员自己带来的武器（CompModuleWeapon 的武器是模块附带、自动生成的）。
    // 下机时把「步行拿不动的」或「指定放在架上的」武器留在架上，上机后自动回到手上；驾驶员倒地时收回架上，不会掉落。
    // 物品形态和穿戴形态都要挂这个组件，武器才会跟着模块转换。
    public class CompWeaponRack : ThingComp, IThingHolder, IModuleDataTransfer, IExosuitGearHandler, IModuleWreckHandler
    {
        private ThingOwner<ThingWithComps> innerContainer;
        // 指定放在架上的武器；拿在手上时不在容器里，所以另外记着
        private ThingWithComps bound;
        // 等驾驶员能用武器时自动拿回手上
        private bool redraw;

        public CompProperties_WeaponRack Props => (CompProperties_WeaponRack)props;

        public Pawn Wearer => (parent as Apparel)?.Wearer;

        public ThingWithComps Stored => innerContainer.Count > 0 ? innerContainer[0] : null;

        public ThingWithComps Bound => bound is { Destroyed: false } ? bound : null;

        // 画在架上的武器：存放中的，或驾驶员拿着但没征召时的指定武器
        public ThingWithComps DisplayWeapon
        {
            get
            {
                if (Stored != null) return Stored;
                ThingWithComps held = Wearer?.equipment?.Primary;
                return held != null && held == Bound ? held : null;
            }
        }

        private bool Usable => !parent.IsWreckedModule();

        public CompWeaponRack()
        {
            innerContainer = new ThingOwner<ThingWithComps>(this, true, LookMode.Deep);
        }

        // 驾驶员身上能用的武器架
        public static CompWeaponRack For(Pawn pawn)
        {
            List<Apparel> worn = pawn?.apparel?.WornApparel;
            if (worn == null) return null;
            foreach (Apparel a in worn)
            {
                if (a.TryGetComp(out CompWeaponRack rack) && rack.Usable) return rack;
            }
            return null;
        }

        // 取走模块里存放的武器（拆解、损毁等模块即将消失的时候）；没有就回传 null
        public static Thing TakeStoredFrom(Thing module)
        {
            return module.TryGetComp(out CompWeaponRack rack) ? rack.TakeStored() : null;
        }

        public bool Accepts(ThingWithComps weapon)
        {
            return weapon is { Destroyed: false } && weapon.def.IsWeapon && weapon.def.equipmentType == EquipmentType.Primary
                && !weapon.def.destroyOnDrop && !weapon.HasComp<CompApparelForcedWeapon>()
                && (Props.maxMass <= 0f || weapon.GetStatValue(StatDefOf.Mass) <= Props.maxMass);
        }

        #region 存取

        // 把驾驶员手上的武器收进空的武器架
        public bool TryStowHeld(Pawn pawn)
        {
            ThingWithComps held = pawn?.equipment?.Primary;
            if (!Usable || Stored != null || !Accepts(held)) return false;
            pawn.equipment.Remove(held);
            if (!innerContainer.TryAdd(held))
            {
                Log.Error($"[Exosuit] {parent} could not store {held}.");
                pawn.equipment.AddEquipment(held);
                return false;
            }
            redraw = false;
            Dirty(pawn);
            return true;
        }

        // 把架上的武器拿到手上；手上原本的武器放到空出来的架上，放不下就收进背包
        public bool TryDraw(Pawn pawn, out string reason)
        {
            reason = null;
            ThingWithComps weapon = Stored;
            if (weapon == null || !Usable || !CanHold(pawn)) return false;

            ThingWithComps held = pawn.equipment.Primary;
            bool forced = held != null && held.HasComp<CompApparelForcedWeapon>();
            // 拿着模块武器时 CanEquip 一律拒绝，先收起来再判断
            if (forced) pawn.equipment.Remove(held);
            if (!EquipmentUtility.CanEquip(weapon, pawn, out reason))
            {
                if (forced)
                {
                    ThingOwner_TryTransferToContainer.thingListening = null;
                    pawn.equipment.AddEquipment(held);
                }
                return false;
            }
            if (forced) ThingOwner_TryTransferToContainer.thingListening = null;

            innerContainer.Remove(weapon);
            if (held != null && !forced && !TryStowHeld(pawn))
            {
                pawn.equipment.TryTransferEquipmentToContainer(held, pawn.inventory.innerContainer);
            }
            pawn.equipment.AddEquipment(weapon);
            redraw = false;
            Dirty(pawn);
            return true;
        }

        private static bool CanHold(Pawn pawn)
        {
            return pawn is { Dead: false, Downed: false } && pawn.equipment != null
                && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        }

        private ThingWithComps TakeStored()
        {
            ThingWithComps weapon = Stored;
            if (weapon == null) return null;
            innerContainer.Remove(weapon);
            redraw = false;
            Dirty(Wearer);
            return weapon;
        }

        private static void Dirty(Pawn pawn) => pawn?.Drawer?.renderer?.SetAllGraphicsDirty();

        private static void GiveTo(Pawn pawn, ThingWithComps weapon)
        {
            if (weapon == null) return;
            if (CanHold(pawn) && pawn.equipment.Primary == null)
            {
                pawn.equipment.AddEquipment(weapon);
                return;
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer.TryAdd(weapon)) return;
            if (pawn.MapHeld != null) GenPlace.TryPlaceThing(weapon, pawn.PositionHeld, pawn.MapHeld, ThingPlaceMode.Near);
        }

        // 机体刚脱下、模块还没转换时调用：决定武器留在架上还是跟着驾驶员走
        public void Notify_SuitRemoved(Pawn pilot)
        {
            redraw = false;
            if (pilot?.equipment == null || !Usable) return;
            ThingWithComps held = pilot.equipment.Primary;
            if (DroneUtility.IsDrone(pilot))
            {
                // 无人机没有自己的武器，拿着的都放回架上
                if (Accepts(held)) TryStowHeld(pilot);
                return;
            }
            bool storedIsPersonal = Stored != null && Stored != Bound && EquipmentUtility.CanEquip(Stored, pilot);

            if (held != null && Accepts(held) && (held == Bound || !EquipmentUtility.CanEquip(held, pilot)))
            {
                ThingWithComps personal = storedIsPersonal ? TakeStored() : null;
                if (TryStowHeld(pilot)) bound = held;
                GiveTo(pilot, personal);
            }
            else if (held == null && storedIsPersonal)
            {
                GiveTo(pilot, TakeStored());
            }
        }

        // 驾驶员倒地或死亡、即将丢下全部装备时调用
        public void Notify_DroppingEquipment(Pawn pilot)
        {
            ThingWithComps held = pilot.equipment.Primary;
            if (!Accepts(held)) return;
            if (Stored != null && held == Bound)
            {
                // 架上是换下来的随身武器，让位给指定的武器
                GiveTo(pilot, TakeStored());
            }
            if (TryStowHeld(pilot)) redraw = !pilot.Dead;
        }

        #endregion

        #region 上下机与损坏

        public void Notify_PilotGearedUp(Pawn pilot, Exosuit_Core core, GearContext context)
        {
            if (Stored == null) return;
            // 偏好设定已经拿出模块武器时不抢
            if (pilot.equipment?.Primary is ThingWithComps held && held.HasComp<CompApparelForcedWeapon>()) return;
            if (!TryDraw(pilot, out string reason))
            {
                // 昏迷中被装上机：等能动了再拿
                redraw = reason == null;
            }
        }

        public void Notify_PilotGearedDown(Pawn pilot, Exosuit_Core core, GearContext context) { }

        public override void CompTick()
        {
            base.CompTick();
            if (!redraw || !parent.IsHashIntervalTick(60)) return;
            Pawn pilot = Wearer;
            if (Stored == null)
            {
                redraw = false;
                return;
            }
            if (pilot is not { Spawned: true } || !CanHold(pilot)) return;
            if (pilot.equipment.Primary == null) TryDraw(pilot, out _);
            redraw = false;
        }

        public void OnModuleWrecked(Exosuit_Core core)
        {
            redraw = false;
            Map map = parent.MapHeld;
            if (map == null) return;
            // 不在地图上时留在架内，拆解模块时会一并取出
            Thing weapon = TakeStored();
            if (weapon != null) GenPlace.TryPlaceThing(weapon, parent.PositionHeld, map, ThingPlaceMode.Near);
        }

        public void OnFrameDisabled(Exosuit_Core core) { }

        #endregion

        #region 模块转换

        public void SaveDataFrom(Thing source) { }

        // 来源模块的组件把武器直接交给目标模块的组件，维持同一件物品（品质、生物编码、弹药都不变）
        public void RestoreDataTo(Thing target)
        {
            if (!target.TryGetComp(out CompWeaponRack other) || other == this) return;
            other.bound = Bound;
            ThingWithComps weapon = TakeStored();
            if (weapon != null) other.innerContainer.TryAdd(weapon);
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            base.PostDestroy(mode, previousMap);
            if (previousMap != null && mode != DestroyMode.QuestLogic)
            {
                innerContainer.TryDropAll(parent.PositionHeld, previousMap, ThingPlaceMode.Near);
            }
            innerContainer.ClearAndDestroyContents();
        }

        #endregion

        #region 介面

        public override IEnumerable<Gizmo> CompGetWornGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetWornGizmosExtra()) yield return g;
            Pawn pilot = Wearer;
            if (pilot is not { IsColonistPlayerControlled: true } || !Usable) yield break;
            ThingWithComps held = pilot.equipment?.Primary;
            if (Stored != null)
            {
                yield return new Command_Action
                {
                    defaultLabel = "MF_WeaponRack_Draw".Translate(Stored.LabelNoParenthesisCap),
                    defaultDesc = "MF_WeaponRack_Draw_Desc".Translate(),
                    icon = Stored.def.uiIcon,
                    iconAngle = Stored.def.uiIconAngle,
                    defaultIconColor = Stored.def.uiIconColor,
                    action = DrawByPlayer,
                };
            }
            else if (Accepts(held))
            {
                yield return new Command_Action
                {
                    defaultLabel = "MF_WeaponRack_Stow".Translate(),
                    defaultDesc = "MF_WeaponRack_Stow_Desc".Translate(held.LabelNoParenthesisCap),
                    icon = TexCommand.AttackMelee,
                    action = StowByPlayer,
                };
            }
        }

        // 拆下来的武器架：把里面的武器取出来
        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (Stored == null || !parent.Spawned) yield break;
            yield return new Command_Action
            {
                defaultLabel = "MF_WeaponRack_Unload".Translate(Stored.LabelNoParenthesisCap),
                defaultDesc = "MF_WeaponRack_Unload_Desc".Translate(),
                icon = Stored.def.uiIcon,
                iconAngle = Stored.def.uiIconAngle,
                defaultIconColor = Stored.def.uiIconColor,
                action = UnloadByPlayer,
            };
        }

        [SyncMethod]
        public void DrawByPlayer()
        {
            Pawn pilot = Wearer;
            if (pilot == null) return;
            if (TryDraw(pilot, out string reason)) pilot.equipment.Primary?.def.soundInteract?.PlayOneShot(pilot);
            else if (!reason.NullOrEmpty()) Messages.Message(reason, pilot, MessageTypeDefOf.RejectInput, false);
        }

        [SyncMethod]
        public void StowByPlayer()
        {
            Pawn pilot = Wearer;
            ThingWithComps held = pilot?.equipment?.Primary;
            if (held == null || !TryStowHeld(pilot)) return;
            bound = held;
            held.def.soundInteract?.PlayOneShot(pilot);
        }

        [SyncMethod]
        public void UnloadByPlayer()
        {
            if (parent.Spawned && Stored != null) innerContainer.TryDropAll(parent.Position, parent.Map, ThingPlaceMode.Near);
        }

        public override string CompInspectStringExtra()
        {
            return Stored == null ? null : "MF_WeaponRack_Contains".Translate(Stored.LabelCap).ToString();
        }

        public override string TransformLabel(string label)
        {
            return Stored == null ? label : (string)"MF_WeaponRack_Label".Translate(label, Stored.def.label);
        }

        #endregion

        // 没穿在身上时把武器的重量算进模块（搬运、商队）；穿着时和拿在手上一样不占机体载重
        public override float GetStatOffset(StatDef stat)
        {
            if (stat != StatDefOf.Mass || Stored == null || Wearer != null) return 0f;
            return Stored.GetStatValue(StatDefOf.Mass);
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public ThingOwner GetDirectlyHeldThings() => innerContainer;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Deep.Look(ref innerContainer, "rackWeapon", this);
            Scribe_References.Look(ref bound, "rackBound");
            Scribe_Values.Look(ref redraw, "rackRedraw", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                innerContainer ??= new ThingOwner<ThingWithComps>(this, true, LookMode.Deep);
            }
        }
    }

    public class CompProperties_WeaponRack : CompProperties
    {
        public CompProperties_WeaponRack()
        {
            compClass = typeof(CompWeaponRack);
        }

        // 能放的武器重量上限（kg）；0 或以下不限制
        public float maxMass = -1f;

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string e in base.ConfigErrors(parentDef)) yield return e;
            CompProperties_ExosuitModule module = parentDef.GetCompProperties<CompProperties_ExosuitModule>();
            ThingDef other = parentDef.IsApparel ? module?.ItemDef : module?.EquipedThingDef;
            if (other != null && other != parentDef && !other.comps.Any(c => c is CompProperties_WeaponRack))
            {
                yield return $"CompProperties_WeaponRack must also be on {other.defName}, or the stored weapon is lost when the module is converted.";
            }
            if (parentDef.IsApparel && parentDef.tickerType != TickerType.Normal)
            {
                yield return "CompProperties_WeaponRack needs <tickerType>Normal</tickerType> on the worn form.";
            }
        }
    }
}
