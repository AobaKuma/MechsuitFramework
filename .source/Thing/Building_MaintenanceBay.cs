using System;
using System.Collections.Generic;
using System.Linq;
using Exosuit.Misc;
using RimWorld;
using RimWorld.Utility;
using UnityEngine;
using Verse;
using Verse.AI;
using Multiplayer.API;


namespace Exosuit
{
    //维修 TODO: 统一为一个整备的工作，先装弹，再维修 (Repair TODO: The entire maintenance process is unified into one step: first load the ammunition, then perform repairs.)
    public partial class Building_MaintenanceBay : Building
    {
        public CompAffectedByFacilities CompAffectedBy => GetComp<CompAffectedByFacilities>();
        public List<Building_Storage> LinkedStorages { get
            {
                List<Building_Storage> storages = [];
                CompAffectedBy?.LinkedFacilitiesListForReading.ForEach(t => {
                    if (t is Building_Storage bs) storages.Add(bs); 
                });
                return storages;
            } 
        }
        // 没有 BayExtension 的龙门架（子模组漏写）视为什么都不支援，不再 NRE
        public BayExtension Ext=>extension??=def.GetModExtension<BayExtension>() ?? BayExtension.Default;
        private BayExtension extension;
        public bool CanRepair =>Ext.canRepair&& Faction.IsPlayer && autoRepair ;
        public bool CanReload => Ext.canLoad&&Faction.IsPlayer && autoReload   ;
        public bool NeedRepair //只要有一個需要修，那就能修 (If there's even one thing that needs fixing, then it can be fixed.)
        {
            get
            {
                if (!Spawned || !CanRepair) return false;
                if (SubjectDamaged)
                {
                    LessonAutoActivator.TeachOpportunity(ConceptDef.Named("WG_Gantry_Repair"), OpportunityType.Important);
                    return true;
                }
                return false;
            }
        }
        public bool NeedReload => CanReload && !HackLocked && GetFirstNeedReload() != null;
        
        // 是否需要清空弹药背包（CE 模块实现 IAmmoBackpackClearable 接口）
        public bool NeedClearAmmoBackpack => CanReload && GetFirstNeedClearAmmoBackpack() != null;

        protected bool autoRepair = true;
        protected bool autoReload = true;
        
        public IReloadableComp GetFirstNeedReload()
        {
            // 先检查原版的 CompApparelReloadable
            var result = ReloadableUtility.FindSomeReloadableComponent(MaintenanceSubject, false);
            if (result != null) return result;

            return GetAllNeedReload().FirstOrDefault();
        }

        // 枚举所有需装填组件
        // 用于避免单组件缺弹堵塞整条装弹队列
        public IEnumerable<IReloadableComp> GetAllNeedReload()
        {
            Pawn subject = MaintenanceSubject;
            if (subject?.apparel == null) yield break;

            foreach (Apparel item in subject.apparel.WornApparel)
            {
                if (item is not ThingWithComps twc) continue;

                foreach (var comp in twc.AllComps)
                {
                    if (comp is not IReloadableComp reloadable || !reloadable.NeedsReload(true))
                        continue;

                    // 跳过需要清空的弹药背包
                    if (comp is IAmmoBackpackClearable clearable && clearable.NeedsClear)
                        continue;

                    yield return reloadable;
                }
            }
        }

        // 按弹药类型匹配需装填组件
        // 用于装弹时给携带弹药找到正确组件
        public IReloadableComp GetReloadableForAmmo(ThingDef ammoDef)
        {
            if (ammoDef == null) return null;

            foreach (var reloadable in GetAllNeedReload())
            {
                if (reloadable.AmmoDef == ammoDef)
                    return reloadable;
            }
            return null;
        }
        
        // 获取第一个需要清空的弹药背包
        public IAmmoBackpackClearable GetFirstNeedClearAmmoBackpack()
        {
            Pawn subject = MaintenanceSubject;
            if (subject?.apparel == null) return null;
            
            foreach (Apparel item in subject.apparel.WornApparel)
            {
                if (item is not ThingWithComps twc) continue;
                
                foreach (var comp in twc.AllComps)
                {
                    if (comp is IAmmoBackpackClearable clearable && clearable.NeedsClear)
                    {
                        return clearable;
                    }
                }
            }
            return null;
        }
        // 整备对象有可修的损伤（不看自动修理开关，自动维修臂用）
        public bool SubjectDamaged => !HackLocked && SubjectCore is Exosuit_Core core && core.Damaged && SubjectModules.Any(NeedsRepair);
        // 耐久归零（完全损坏）的模块不修，只能拆除回收（功能 E）
        public static bool NeedsRepair(Apparel module)
        {
            var comp = module?.GetComp<CompSuitModule>();
            return comp != null && !comp.Wrecked && comp.HP > 0 && comp.HP < comp.MaxHP;
        }
        public void Repair(int amount = 1)
        {
            Exosuit_Core core = SubjectCore;
            if (core == null) return;
            foreach (Apparel item in SubjectModules)
            {
                if (!NeedsRepair(item)) continue;
                var comp = item.GetComp<CompSuitModule>();
                comp.HP = Math.Min(comp.HP + amount, comp.MaxHP);
                core.SetHPDirty();
                return;
            }
        }
    }

    public partial class Building_MaintenanceBay : Building
    {
        //methods override
        public override IEnumerable<Gizmo> GetGizmos()
        {
            if (HasGearCore && Faction.IsPlayer)
            {
                var assignable = GetComp<CompAssignableToPawn_Parking>();
                if (assignable != null && assignable.AssignedPawnsForReading.Any())
                {
                    Command_Action command_assignedGetIn = new()
                    {
                        defaultLabel = "WG_GetInAssigned".Translate(),
                        icon = Resources.WG_GetInWalker,
                        action = delegate
                        {

                            var cand =
                                assignable.AssignedPawnsForReading.Where(p => p.MapHeld == MapHeld && p.Spawned
                                    && !p.DeadOrDowned && CanAcceptPawn(p));
                            if (cand.Count() > 1)
                            {
                                Find.WindowStack.Add(new FloatMenu(
                                    cand.Select(p => new FloatMenuOption(p.NameShortColored, delegate
                                    {
                                        [SyncMethod]
                                        void SyncGetInManyPawns()
                                        {
                                            p.jobs.StartJob(
                                                JobMaker.MakeJob(
                                                    JobDefOf.WG_GetInWalkerCore, this), JobCondition.InterruptForced);
                                        }

                                        MechUtility.ConfirmBoardingThen(p, this, SyncGetInManyPawns);
                                    })).ToList()
                                ));
                            }
                            else if (cand.Any())
                            {
                                [SyncMethod]
                                void SyncGetInOnePawn()
                                {
                                    cand.First().jobs.StartJob(JobMaker.MakeJob(JobDefOf.WG_GetInWalkerCore, this),
                                        JobCondition.InterruptForced);
                                }

                                MechUtility.ConfirmBoardingThen(cand.First(), this, SyncGetInOnePawn);
                            }
                        }
                    };

                    if (!assignable.AssignedPawnsForReading.Any(p =>
                            p.MapHeld == MapHeld && p.Spawned && !p.DeadOrDowned && CanAcceptPawn(p)))
                    {
                        command_assignedGetIn.Disable("WG_NoAvailablePilot".TranslateSimple());
                    }

                    yield return command_assignedGetIn;
                }

                Command_Target command_GetIn = new()
                {
                    defaultLabel = "WG_GetIn".Translate(),
                    icon = Resources.WG_GetInWalker,
                    targetingParams = TargetingParameters.ForPawns(),
                    action = (tar) =>
                    {
                        [SyncMethod]
                        void SyncGetIn()
                        {
                            if (tar.Pawn == null || !CanAcceptPawn(tar.Pawn) || tar.Pawn.Downed) return;
                            tar.Pawn.jobs.StartJob(JobMaker.MakeJob(JobDefOf.WG_GetInWalkerCore, this),
                                JobCondition.InterruptForced);
                        }

                        if (tar.Pawn == null || !CanAcceptPawn(tar.Pawn) || tar.Pawn.Downed) return;
                        MechUtility.ConfirmBoardingThen(tar.Pawn, this, SyncGetIn);
                    }
                };
                yield return command_GetIn;

                Command_Toggle toggle_autoRepair = new()
                {
                    icon = Resources.WG_AutoRepair,
                    defaultLabel = "WG_AutoRepair".Translate(),
                    defaultDesc = "WG_AutoRepair_Desc".Translate(),
                    isActive = () => autoRepair,
                    toggleAction = delegate
                    {
                        [SyncMethod]
                        void SyncAutoRepair()
                        {
                            autoRepair = !autoRepair;
                        }

                        SyncAutoRepair();
                    }
                };
                if (!Ext.isTemporary) yield return toggle_autoRepair;

                // 上机默认武器偏好
                if (HasAnyModuleWeapon)
                {
                    var pilotWeaponDef = DefDatabase<ThingDef>.GetNamedSilentFail("Gun_BoltActionRifle");
                    Texture pilotTex = pilotWeaponDef?.uiIcon ?? TexCommand.AttackMelee;
                    Texture moduleTex = GetPreferredModuleWeapon()?.Weapon?.def?.uiIcon ?? TexCommand.AttackMelee;

                    var prefer = new Gizmo_DualWeaponToggle
                    {
                        // 左驾驶员右模块
                        texA = pilotTex,
                        texB = moduleTex,
                        aIsActiveGetter = () => !preferModuleWeapon,
                        idleLabelGetter = () => (preferModuleWeapon
                            ? "WG_PreferModuleWeapon_Idle_Module"
                            : "WG_PreferModuleWeapon_Idle_Pilot").TranslateSimple(),
                        hoverLabelGetter = () => (preferModuleWeapon
                            ? "WG_PreferModuleWeapon_Hover_ToPilot"
                            : "WG_PreferModuleWeapon_Hover_ToModule").TranslateSimple(),
                        descGetter = () => "WG_PreferModuleWeapon_Desc".TranslateSimple(),
                        action = delegate
                        {
                            [SyncMethod]
                            void SyncPreferModule()
                            {
                                preferModuleWeapon = !preferModuleWeapon;
                            }
                            SyncPreferModule();
                        }
                    };
                    yield return prefer;

                    // 近战远程优先切换
                    if (HasMeleeModuleWeapon && HasRangedModuleWeapon)
                    {
                        Texture meleeTex = EnumerateModuleWeapons()
                            .FirstOrDefault(c => c.Weapon.def.IsMeleeWeapon)?.Weapon?.def?.uiIcon ?? TexCommand.AttackMelee;
                        Texture rangedTex = EnumerateModuleWeapons()
                            .FirstOrDefault(c => c.Weapon.def.IsRangedWeapon)?.Weapon?.def?.uiIcon ?? TexCommand.AttackMelee;

                        var meleeRanged = new Gizmo_DualWeaponToggle
                        {
                            // 左远程右近战
                            texA = rangedTex,
                            texB = meleeTex,
                            aIsActiveGetter = () => !preferMeleeModuleWeapon,
                            idleLabelGetter = () => (preferMeleeModuleWeapon
                                ? "WG_PreferMeleeModuleWeapon_Idle_Melee"
                                : "WG_PreferMeleeModuleWeapon_Idle_Ranged").TranslateSimple(),
                            hoverLabelGetter = () => (preferMeleeModuleWeapon
                                ? "WG_PreferMeleeModuleWeapon_Hover_ToRanged"
                                : "WG_PreferMeleeModuleWeapon_Hover_ToMelee").TranslateSimple(),
                            descGetter = () => "WG_PreferMeleeModuleWeapon_Desc".TranslateSimple(),
                            action = delegate
                            {
                                [SyncMethod]
                                void SyncPreferMelee()
                                {
                                    preferMeleeModuleWeapon = !preferMeleeModuleWeapon;
                                }
                                SyncPreferMelee();
                            }
                        };
                        yield return meleeRanged;
                    }
                }
            }

            foreach (Gizmo gizmo in GetDockingGizmos())
            {
                yield return gizmo;
            }
            foreach (Gizmo gizmo in GetCaptureGizmos())
            {
                yield return gizmo;
            }
            foreach (Gizmo gizmo in GetCapabilityGizmos())
            {
                yield return gizmo;
            }
            foreach (Gizmo gizmo in GetUnmannedGizmos())
            {
                yield return gizmo;
            }

            if (Prefs.DevMode == true && DebugSettings.godMode == true)
            {
                Command_Action command_renderTree = new()
                {
                    defaultLabel = "Show Render Tree",
                    action = () => { Find.WindowStack.Add(new Dialog_DebugRenderTreeFixed(Dummy)); }

                };
                yield return command_renderTree;
            }

            foreach (Gizmo gizmo in base.GetGizmos())
            {
                yield return gizmo;
            }
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // 遍历假人身上的全部衣物而不是缓存，缓存过期时也不会漏掉模块
            EjectAllModules(MapHeld, PositionHeld);
            dockedPilot = null;
            if (dummy != null)
            {
                pawnsInBuilding.Remove(dummy);
                dummy.Destroy();
                dummy = null;
            }
            base.Destroy(mode);
        }
        
        static Building_MaintenanceBay()
        {
            GameComp_Tool.RegisterStaticCacheCleaner(pawnsInBuilding.Clear);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref autoRepair, "autoRepair",true);
            Scribe_Values.Look(ref preferModuleWeapon, "preferModuleWeapon", false);
            Scribe_Values.Look(ref preferMeleeModuleWeapon, "preferMeleeModuleWeapon", false);

            // 只存模块，不存假人（旧档的 cachedPawn 也在这里迁移）
            ExposeModules();
            ExposeDocking();
            ExposeCapture();
            ExposeAssist();
            ExposeUnmanned();

            // 序列化待处理的模块工作队列
            Scribe_Collections.Look(ref pendingModuleWork, "pendingModuleWork", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                pendingModuleWork ??= [];
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    if (dummy != null) GantryDummyUtility.TryAssignIdeo(dummy);
                    TryUpdateCache(true);
                });
            }
        }
    }
    //给Itab提供的功能
    public partial class Building_MaintenanceBay
    {
        protected bool isCacheDirty = true;
        public void SetCacheDirty()
        {
            isCacheDirty = true;
            LongEventHandler.ExecuteWhenFinished(() => TryUpdateCache(true));
        }


        private static readonly List<SlotDef> toRemove = [];

        public readonly Dictionary<SlotDef, Thing> occupiedSlots = [];
        public readonly Dictionary<int, SlotDef> positionWSlot = new(7);
        public List<CompSuitModule> ComponentsCache { get; protected set; } = [];
        public bool HasGearCore => Core != null;

        public Exosuit_Core Core { get; protected set; }
        public void TryUpdateCache(bool force = false)
        {
            if (!force && !isCacheDirty)
            {
                return;
            }
            // 已经拆除：不要为了重算缓存再生成假人
            if (Destroyed) return;
            Core = null;

            occupiedSlots.Clear();
            positionWSlot.Clear();

            ComponentsCache.Clear();

            foreach (Apparel a in Dummy.apparel.WornApparel)
            {
                // 跳过非模块衣物；原来这里直接 return，缓存建一半，龙门架被拆时没进缓存的模块会丢
                if (a.GetComp<CompSuitModule>() is not CompSuitModule comp)
                {
                    continue;
                }

                foreach (SlotDef s in comp.Props.occupiedSlots)
                {
                    occupiedSlots[s] = a;
                    positionWSlot[s.uiPriority] = s;
                }
                ComponentsCache.Add(comp);
                if (a is Exosuit_Core c)
                {
                    Core = c;
                }
            }

            Core?.ModuleRecache();
            PreviewCapabilities.Rebuild(ComponentsCache.Select(c => (Thing)c.parent));
            //GraphicRecache(); 衣服改变会自动更新贴图cache
            isCacheDirty = false;
        }
/*        private void GraphicRecache()
        {
            cachePawn.Drawer.renderer.EnsureGraphicsInitialized();
            cachePawn.Drawer.renderer.SetAllGraphicsDirty();
        }*/
        // 拆下模块：完好的转回物品，完全损坏的按原版拆除比例拆成原料（§7.2）
        protected void RemoveModule(Thing t)
        {
            if (t == null || dummy == null) return;
            if (!DummyApparels.Contains(t)) return;
            foreach (Thing output in MechUtility.ConvertOrSalvage(t))
            {
                StoreOrDropNearby(output);
            }
        }

        // 优先放进连结的储物架，放不下就放交互格附近
        private void StoreOrDropNearby(Thing moduleItem)
        {
            if (moduleItem == null) return;
            foreach (Building_Storage b in LinkedStorages)
            {
                if (!b.Accepts(moduleItem)) continue;
                foreach (IntVec3 cell in b.slotGroup)
                {
                    if (StoreUtility.IsGoodStoreCell(cell, Map, moduleItem, null, Faction)
                        && GenPlace.TryPlaceThing(moduleItem, cell, Map, ThingPlaceMode.Direct))
                    {
                        return;
                    }
                }
            }
            // 储物架放不下时退到交互格附近，Direct 失败会让物品悬空丢失
            if (!GenPlace.TryPlaceThing(moduleItem, InteractionCell, Map, ThingPlaceMode.Near))
            {
                Log.Error($"[Exosuit] {this} could not place removed module {moduleItem}.");
            }
        }
        public void RemoveModules(SlotDef slot, bool updateNow = true)
        {
            if (!occupiedSlots.ContainsKey(slot)) return;
            SetCacheDirty();
            toRemove.Clear();
            GetSupportedSlotRecur(slot);
            foreach (var s in toRemove)
            {
                if (occupiedSlots.TryGetValue(s, out var t))
                {
                    RemoveModule(t);
                }

            }

            if (updateNow)
            {
                TryUpdateCache(true);
            }
        }

        public void AddOrReplaceModule(Thing thing)
        {
            if (!thing.TryGetComp(out CompSuitModule comp)) return;
            Thing converted = MechUtility.Conversion(thing);
            if (converted is not Apparel a)
            {
                // 转换结果不是穿戴物（def 配置错误），原物已被转换销毁，至少把结果留在地上
                if (converted != null) DropModule(converted);
                return;
            }
            if (comp.Props.occupiedSlots.Any(slot => slot.isCoreFrame))
            {
                //如果這個要裝上的模塊是CoreFrame，清空所有。
                ClearAllModules();
            }
            else foreach (SlotDef s in a.GetComp<CompSuitModule>().Slots)
                {
                    RemoveModules(s, false);
                }
            TryPutOnDummy(a);
            TryUpdateCache(true);
        }
        private void GetSupportedSlotRecur(SlotDef slotDef)
        {
            if (!slotDef.supportedSlots.NullOrEmpty())
            {
                foreach (var s in slotDef.supportedSlots)
                {
                    GetSupportedSlotRecur(s);
                }
            }
            toRemove.Add(slotDef);
        }
        public void ClearAllModules()
        {
            DummyModules.ForEach(RemoveModule);
            TryUpdateCache(true);
        }

        public IEnumerable<Thing> GetAvailableModules(SlotDef slotDef, bool IsCore = false)
        {
            foreach (Building_Storage s in LinkedStorages)
            {
                foreach (Thing module in s.slotGroup.HeldThings)
                {
                    if (!module.TryGetComp(out CompSuitModule c)) continue;
                    // 完全损坏的模块不能安装
                    if (c.Wrecked) continue;
                    
                    // 跳过被其他整备架预留的模块
                    if (IsModuleReservedByAnyGantry(module, this)) continue;
                    
                    if (IsCore)
                    {
                        if (!c.Props.occupiedSlots.Any(s => s.isCoreFrame)) continue;
                    }
                    else
                    {
                        if (!c.Props.occupiedSlots.Contains(slotDef)) continue;
                    }
                    yield return module;
                }
            }
        }

        //在上機時把連接架子的物品放到駕駛員身上
        public void PlaceShelfItemToPilot(Pawn pilotPawn)
        {
            if (pilotPawn.inventory == null) return;
            if (MassUtility.FreeSpace(pilotPawn) <= 0) return; //如果满了就不放了
            if (LinkedStorages.NullOrEmpty()) return; //如果没有连接架子就不放了

            List<Building_Storage> _cache = LinkedStorages.Where(s => s.GetComp<CompModuleStorage>() == null).ToList();
            foreach (var storage in _cache)
            {
                foreach (Thing item in storage.slotGroup.HeldThings)
                {
                    if (MassUtility.FreeSpace(pilotPawn) < item.GetStatValue(StatDefOf.Mass)) continue;

                    item.DeSpawnOrDeselect(); //先取消选择和去除地图上的物品
                    pilotPawn.inventory.innerContainer.TryAddOrTransfer(item);
                }
            }
        }
        //在下机时把驾驶员身上(能被架子收起的)的物品放到连接架子上
        public void PlaceInventoryItemToShelf(Pawn pilotPawn)
        {
            if (pilotPawn.inventory == null) return;
            if (!pilotPawn.inventory.innerContainer.Any) return;
            if (LinkedStorages.NullOrEmpty()) return; //如果没有连接架子就不放了

            List<Thing> _cacheThings = new List<Thing>();
            foreach (var item in pilotPawn.inventory.innerContainer)
            {
                foreach (var shelf in LinkedStorages)
                {
                    if (shelf.Accepts(item) && shelf.SpaceRemainingFor(item.def) != 0)
                    {
                        _cacheThings.Add(item);
                        break; //如果这个架子能放这个物品，就不再检查其他架子了
                    }
                }
            }
            if (_cacheThings.Any())
            {
                List<Building_Storage> _cache = LinkedStorages.Where(s => s.GetComp<CompModuleStorage>() == null).ToList();
                foreach (var item in _cacheThings)
                {
                    //遍历所有架子，找到能放下这个物品的架子
                    Building_Storage shelf = _cache.Where(s => s.Accepts(item) && s.SpaceRemainingFor(item.def) != 0).First();
                    if (shelf != null)
                    {
                        foreach (IntVec3 cell in shelf.slotGroup)
                        {
                            if (StoreUtility.IsGoodStoreCell(cell, Map, item, null, Faction))
                            {
                                pilotPawn.inventory.innerContainer.Remove(item); //尝试将物品从驾驶员的背包中移除
                                pilotPawn.inventory.Notify_ItemRemoved(item);
                                GenPlace.TryPlaceThing(item, cell, Map, ThingPlaceMode.Direct);
                                break;
                            }
                        }
                    }
                }
            }
        }
    }
    //穿脱龙骑兵
    public partial class Building_MaintenanceBay
    {
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn) //選擇殖民者後右鍵
        {

            if (!selPawn.CanReach(this, PathEndMode.InteractionCell, Danger.Deadly))
            {
                yield return new FloatMenuOption("CannotEnterBuilding".Translate(this) + ": " + "NoPath".Translate().CapitalizeFirst(), null);
                yield break;
            }
            var baseAc = AcceptablePawnKind(selPawn);
            if (!baseAc)
            {
                yield return new(baseAc.Reason, null);
                yield break;
            }
            //p b hasCore
            //T T  F Ocuppied
            //T F  T 
            //F T  T 
            //F F  F NoCore
            bool pawnHasCore = selPawn.PawnWearingExosuitCore();
            bool bayHasCore = HasGearCore;
            Pawn docked = DockedPilot;
            if (docked != null && docked != selPawn)
            {
                yield return new("WG_BayOccupied".TranslateSimple(), null);
                yield break;
            }

            // 架上有机体、驾驶员没穿：登机
            if (bayHasCore && !pawnHasCore)
            {
                AcceptanceReport accept = CanAcceptPawn(selPawn);
                if (!accept)
                {
                    yield return new(accept.Reason, null);
                    yield break;
                }
                yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("EnterBuilding".Translate(this), delegate
                {
                    MechUtility.ConfirmBoardingThen(selPawn, this, () =>
                        selPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.WG_GetInWalkerCore, this), JobTag.DraftedOrder));
                }), selPawn, this);
                yield break;
            }

            if (!bayHasCore && ReservedDrone is Pawn drone)
            {
                yield return new("MF_Unmanned_Away".Translate(drone.LabelShort), null);
                yield break;
            }

            // 架上是空的、驾驶员穿着机体：下机或对接
            if (!bayHasCore && pawnHasCore)
            {
                AcceptanceReport gearOff = selPawn.CanGearOff();
                if (gearOff)
                {
                    yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("EnterBuilding".Translate(this), delegate
                    {
                        MechUtility.ConfirmGearOffThen(selPawn, () =>
                            selPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.WG_GetOffWalkerCore, this), JobTag.DraftedOrder));
                    }), selPawn, this);
                }
                else
                {
                    yield return new FloatMenuOption("EnterBuilding".Translate(this) + ": " + gearOff.Reason, null);
                }

                if (docked != selPawn)
                {
                    AcceptanceReport dock = CanDock(selPawn);
                    if (dock)
                    {
                        yield return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption("MF_DockAtGantry".Translate(), delegate
                        {
                            OrderDock(selPawn, this);
                        }), selPawn, this);
                    }
                    else if (Ext.CanDock && !dock.Reason.NullOrEmpty())
                    {
                        yield return new FloatMenuOption("MF_DockAtGantry".Translate() + ": " + dock.Reason, null);
                    }
                }
                yield break;
            }

            if (bayHasCore)
            {
                yield return new("WG_BayOccupied".TranslateSimple(), null);
            }
            else
            {
                yield return new("WG_BayHasNoCore".TranslateSimple(),null);
            }
        }
        public AcceptanceReport CanReach(Thing thing)
        {
            if (thing == null) return false;
            if (!thing.MapHeld.reachability.CanReach(thing.Position, this.InteractionCell, PathEndMode.OnCell, TraverseMode.ByPawn, Danger.Deadly)) return false;
            return true;
        }
        public virtual AcceptanceReport CanAcceptPawn(Pawn pawn)
        {
            AcceptanceReport baseAc = AcceptablePawnKind(pawn);
            if (!baseAc)
            {
                return baseAc;
            }
            if (pawn.apparel.WornApparel.HasCore())
            {
                return "WG_Disabled_AlreadyHasCoreFrame".Translate(pawn.Name.ToString()).CapitalizeFirst();
            }
            if (!HasGearCore)
            {
                return "WG_Disabled_NoCoreFrame".Translate().CapitalizeFirst();
            }
            if (HackLocked)
            {
                return "MF_Bay_HackLocked".Translate();
            }
            if (CoreWrecked)
            {
                return "MF_Bay_CoreWrecked".Translate();
            }
            AcceptanceReport wearReport = CanWearAllModules(pawn);
            if (!wearReport)
            {
                return wearReport;
            }
            AcceptanceReport capabilityReport = MechUtility.CanGearUpCapabilities(pawn, this);
            if (!capabilityReport)
            {
                return capabilityReport;
            }

            return true;
        }

        // 驾驶员能否穿上架上全部模块：种族限制（HAR 等）、发育阶段、缺失肢体、生物编码。
        // Wear() 遇到这些情况会直接 return，先在这里挡下，避免上机时模块悬空。
        public AcceptanceReport CanWearAllModules(Pawn pawn) => CanWearModules(pawn, DummyModules, AllowsMissingParts);

        // assisted：机体提供行动辅助，缺肢也能穿
        public static AcceptanceReport CanWearModules(Pawn pawn, List<Apparel> modules, bool assisted)
        {
            if (pawn?.apparel == null) return false;
            foreach (Apparel a in modules)
            {
                if (a == null) continue;
                bool biocodeBlocked = CompBiocodable.IsBiocoded(a) && !CompBiocodable.IsBiocodedFor(a, pawn);
                if (biocodeBlocked || !MobilityAssistUtility.HasPartsToWear(pawn, a.def, assisted) || !a.PawnCanWear(pawn, ignoreGender: true))
                {
                    return "WG_CannotWearModule".Translate(pawn.LabelShort, a.LabelNoParenthesisCap);
                }
            }
            return true;
        }
        
        public virtual AcceptanceReport AcceptablePawnKind(Pawn pawn)
        {
            // 有电力组件且没电时才拒绝（原本判断写反，有电时反而拒绝）
            if (GetComp<CompPowerTrader>() is CompPowerTrader power && !power.PowerOn)
            {
                return "NoPower".Translate().CapitalizeFirst();
            }
            if (!pawn.RaceProps.Humanlike || pawn.IsQuestLodger() || !pawn.IsColonist && !pawn.IsSlaveOfColony && !pawn.IsPrisonerOfColony && (pawn.IsColonySubhumanPlayerControlled || pawn.IsGhoul))
            {
                return "PawnNotQualified".Translate(pawn.Name.ToString()).CapitalizeFirst();
            }
            return true ;
        }
        public bool CanGear(Pawn pawn, out Tuple<Apparel,Apparel> cant) => CanGear(pawn, DummyModules, out cant);

        public static bool CanGear(Pawn pawn, List<Apparel> modules, out Tuple<Apparel,Apparel> cant)
        {
            cant=null;
            foreach (Apparel a in modules)
            {
                foreach (var item in pawn.apparel.WornApparel)
                {
                    if (pawn.apparel.IsLocked(item) && !ApparelUtility.CanWearTogether(item.def, a.def, pawn.RaceProps.body))
                    {
                        cant = new(a,item);
                        return false;
                    }
                        
                }
            }
            return true;
        }
        public virtual void GearUp(Pawn pawn)
        {
            if (dummy == null || !HasGearCore) return;
            if (!CanGear(pawn,out var c))
            {
                Log.Error($"Conflict Apparels {c.Item1} => {c.Item2}");
            }
            AcceptanceReport wearReport = CanWearAllModules(pawn);
            if (!wearReport)
            {
                Messages.Message(wearReport.Reason, pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            Exosuit_Core core = Core;
            bool assisted = AllowsMissingParts;
            List<Apparel> worn = [];
            foreach (Apparel a in DummyModules)
            {
                DummyApparels.Remove(a);
                MobilityAssistUtility.WearModule(pawn, a, assisted);
                if (a.Wearer == pawn)
                {
                    worn.Add(a);
                    continue;
                }

                // 预检之外的限制（其他模组的补丁）把 Wear 拦下了：整套退回假人，不让模块悬空
                Log.Warning($"[Exosuit] {pawn} could not wear {a} from {this}; returning the whole suit to the gantry.");
                TryPutOnDummy(a);
                foreach (Apparel w in worn)
                {
                    TryPutOnDummy(w);
                }
                TryUpdateCache(true);
                Messages.Message("WG_CannotWearModule".Translate(pawn.LabelShort, a.LabelNoParenthesisCap), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            core.Notify_Equipped(pawn);
            core.ModuleRecache();
            Core = null;
            SetCacheDirty();
            PlaceShelfItemToPilot(pawn);
            ApplyWeaponPreferenceOnGearUp(pawn);
            Notify_AssistGearedUp();
            ExosuitEvents.NotifyGearedUp(pawn, core, assistedGearUp ? GearContext.Assisted : GearContextHere);
        }
        public virtual void GearDown(Pawn pawn)
        {
            if (HasGearCore) return;
            // 保留给出勤中的无人机
            if (ReservedDrone is Pawn reserved && reserved != pawn) return;
            if (!pawn.TryGetExosuitCore(out Exosuit_Core wornCore)) return;
            // 最后一道防线：所有下机入口都应该先检查过 CanGearOff
            AcceptanceReport gearOff = pawn.CanGearOff();
            if (!gearOff)
            {
                Log.Warning($"[Exosuit] {pawn} tried to gear down at {this} but cannot: {gearOff.Reason}");
                if (pawn.Faction?.IsPlayer == true && !gearOff.Reason.NullOrEmpty())
                {
                    Messages.Message(gearOff.Reason, pawn, MessageTypeDefOf.RejectInput, false);
                }
                return;
            }
            if (DockedPilot == pawn) dockedPilot = null;

            bool wasStanding = !pawn.Downed;
            CapabilitySet set = wornCore.Capabilities.Copy();
            List<Apparel> removed = MechUtility.RemoveExosuitAndModuleWeapons(pawn); // 在维护龙门架卸甲时不应用额外损坏
            foreach (Apparel a in removed)
            {
                // 直接放进假人的容器：Wear() 会因为假人种族/身体/发育不符而静默返回，模块就丢了
                if (TryPutOnDummy(a) && a is Exosuit_Core core) Core = core;
            }

            SetCacheDirty();
            MechUtility.WeaponDropCheck(pawn);
            PlaceInventoryItemToShelf(pawn);
            ExosuitEvents.NotifyGearedDown(pawn, wornCore, removed, set, GearContextHere);
            if (DroneUtility.IsDrone(pawn))
            {
                // 模块都在架上了，空的无人机不留下
                DroneUtility.Discard(pawn);
                return;
            }
            Notify_AssistGearedDown(pawn, wasStanding);
        }
    }
    // 假人（模块穿戴者与渲染）见 Building_MaintenanceBay.Dummy.cs

    // 模块装卸工作队列
    public partial class Building_MaintenanceBay
    {
        #region 内部类

        // 模块操作请求
        public class ModuleWorkRequest : IExposable
        {
            public SlotDef targetSlot;           // 目标槽位
            public Thing moduleToInstall;        // 要安装的模块（null 表示纯卸载）
            public ThingDef moduleDefToReinstall; // 要重新安装的模块定义（用于保留模块模式）
            public bool needRemoveFirst;         // 是否需要先卸载现有模块
            public bool removeCompleted;         // 卸载是否已完成

            public void ExposeData()
            {
                Scribe_Defs.Look(ref targetSlot, "targetSlot");
                Scribe_References.Look(ref moduleToInstall, "moduleToInstall");
                Scribe_Defs.Look(ref moduleDefToReinstall, "moduleDefToReinstall");
                Scribe_Values.Look(ref needRemoveFirst, "needRemoveFirst");
                Scribe_Values.Look(ref removeCompleted, "removeCompleted");
            }
        }

        #endregion

        #region 字段

        // 模块操作请求队列
        private List<ModuleWorkRequest> pendingModuleWork = [];

        #endregion

        #region 公共方法

        // 是否有待处理的模块工作
        public bool HasPendingModuleWork()
        {
            CleanupInvalidPendingWork();
            return pendingModuleWork.Count > 0;
        }

        // 是否有待卸载的工作（优先处理）
        public bool HasPendingRemove()
        {
            return pendingModuleWork.Any(w => w.needRemoveFirst && !w.removeCompleted);
        }

        // 是否有待安装的工作
        public bool HasPendingInstall()
        {
            return pendingModuleWork.Any(w => 
                (w.moduleToInstall != null || w.moduleDefToReinstall != null) && 
                (!w.needRemoveFirst || w.removeCompleted));
        }

        // 获取下一个待卸载的槽位
        public SlotDef GetPendingRemoveSlot()
        {
            var work = pendingModuleWork.FirstOrDefault(w => w.needRemoveFirst && !w.removeCompleted);
            return work?.targetSlot;
        }

        // 获取下一个待安装的模块
        public Thing GetPendingInstall()
        {
            CleanupInvalidPendingWork();
            var work = pendingModuleWork.FirstOrDefault(w => 
                (w.moduleToInstall != null || w.moduleDefToReinstall != null) && 
                (!w.needRemoveFirst || w.removeCompleted));
            
            if (work == null) return null;
            
            // 如果有直接的模块引用，返回它
            if (work.moduleToInstall != null) return work.moduleToInstall;
            
            // 否则从储物架中查找对应 ThingDef 的模块
            if (work.moduleDefToReinstall != null)
            {
                return FindModuleInStorage(work.moduleDefToReinstall);
            }
            
            return null;
        }
        
        // 从连接的储物架中查找指定 ThingDef 的模块
        private Thing FindModuleInStorage(ThingDef moduleDef)
        {
            if (moduleDef == null) return null;
            
            foreach (Building_Storage storage in LinkedStorages)
            {
                foreach (Thing thing in storage.slotGroup.HeldThings)
                {
                    if (thing.def == moduleDef && !IsModuleReservedByAnyGantry(thing, this))
                    {
                        return thing;
                    }
                }
            }
            return null;
        }

        // 核心框架可以使用各自的核心槽位（空龙门架的界面用的是通用的 Core），但位置是同一个
        private static bool IsSameSlotPosition(SlotDef a, SlotDef b)
        {
            return a == b || (a != null && b != null && a.isCoreFrame && b.isCoreFrame);
        }

        // 获取指定槽位的待安装模块（用于 UI 预览）
        public Thing GetPendingInstallForSlot(SlotDef slot)
        {
            if (slot == null) return null;
            var work = pendingModuleWork.FirstOrDefault(w => 
                IsSameSlotPosition(w.targetSlot, slot) && (w.moduleToInstall != null || w.moduleDefToReinstall != null));
            
            if (work == null) return null;
            
            // 如果有直接的模块引用，返回它
            if (work.moduleToInstall != null) return work.moduleToInstall;
            
            // 否则从储物架中查找对应 ThingDef 的模块
            if (work.moduleDefToReinstall != null)
            {
                return FindModuleInStorage(work.moduleDefToReinstall);
            }
            
            return null;
        }

        // 请求安装/替换模块（由 ITab 调用）
        public void RequestInstallModule(Thing module, bool keepModulesOnCoreReplace = false)
        {
            if (module == null || !module.Spawned) return;
            // 敌方机体破解前不能装（§7.5）；完全损坏的模块不能装
            if (HackLocked || module.IsWreckedModule()) return;
            if (ReservedDrone is Pawn drone)
            {
                Messages.Message("MF_Unmanned_Away".Translate(drone.LabelShort), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!module.TryGetComp(out CompSuitModule comp)) return;
            
            // 检查是否已经有这个模块的请求
            if (pendingModuleWork.Any(w => w.moduleToInstall == module)) return;
            
            // 检查是否是核心框架
            bool isCoreFrame = comp.Props.occupiedSlots.Any(slot => slot.isCoreFrame);

            // 对接中：装到驾驶员身上，核心不走这条路（§2.2.1）
            CleanupInvalidPendingWork();
            Pawn docked = DockedPilot;
            if (docked != null)
            {
                AcceptanceReport report = CanInstallOnPilot(docked, module);
                if (!report)
                {
                    if (!report.Reason.NullOrEmpty()) Messages.Message(report.Reason, this, MessageTypeDefOf.RejectInput, false);
                    return;
                }
            }
            pendingWorkPilot = docked;

            // 如果正在进行核心替换工作，不允许安装非核心模块
            if (!isCoreFrame && IsCoreWorkInProgress())
            {
                Log.Warning("[Exosuit] 核心替换工作进行中，无法安装其他模块");
                return;
            }
            
            if (isCoreFrame)
            {
                // 核心框架：先清除所有现有请求
                pendingModuleWork.Clear();
                
                // 获取新核心支持的槽位
                var newCoreSlot = comp.Props.occupiedSlots.First(s => s.isCoreFrame);
                HashSet<SlotDef> newCoreSupportedSlots = [];
                if (newCoreSlot.supportedSlots != null)
                {
                    foreach (var s in newCoreSlot.supportedSlots)
                    {
                        newCoreSupportedSlots.Add(s);
                    }
                }

                HashSet<SlotDef> newCoreDisabledSlots = [];
                if (!comp.Props.disabledSlots.NullOrEmpty())
                {
                    foreach (var s in comp.Props.disabledSlots)
                    {
                        newCoreDisabledSlots.Add(s);
                    }
                }
                
                // 收集当前安装的非核心模块的 ThingDef（用于保留模块模式）
                List<(SlotDef slot, ThingDef moduleDef)> modulesToReinstall = [];
                if (keepModulesOnCoreReplace)
                {
                    foreach (var kvp in occupiedSlots)
                    {
                        // 完全损坏的模块不保留：拆下时就回收成原料了
                        if (!kvp.Key.isCoreFrame && kvp.Value != null && !kvp.Value.IsWreckedModule())
                        {
                            // 检查新核心是否支持这个槽位
                            if (!newCoreSupportedSlots.Contains(kvp.Key))
                            {
                                continue; 
                            }
                            if (newCoreDisabledSlots.Contains(kvp.Key))
                            {
                                continue;
                            }
                            
                            // 获取物品形态的 ThingDef
                            if (kvp.Value.TryGetComp(out CompSuitModule moduleComp))
                            {
                                if (moduleComp.Props.occupiedSlots.Any(newCoreDisabledSlots.Contains))
                                {
                                    continue;
                                }
                                modulesToReinstall.Add((kvp.Key, moduleComp.Props.ItemDef));
                            }
                        }
                    }
                }
                
                // 为每个已安装的槽位添加卸载请求
                foreach (var slot in occupiedSlots.Keys.ToList())
                {
                    pendingModuleWork.Add(new ModuleWorkRequest
                    {
                        targetSlot = slot,
                        moduleToInstall = null,
                        moduleDefToReinstall = null,
                        needRemoveFirst = true,
                        removeCompleted = false
                    });
                }
                
                // 添加安装核心的请求
                pendingModuleWork.Add(new ModuleWorkRequest
                {
                    targetSlot = newCoreSlot,
                    moduleToInstall = module,
                    moduleDefToReinstall = null,
                    needRemoveFirst = false,
                    removeCompleted = true
                });
                
                // 如果保留模块，添加重新安装请求（使用 ThingDef）
                if (keepModulesOnCoreReplace)
                {
                    foreach (var (slot, moduleDef) in modulesToReinstall)
                    {
                        pendingModuleWork.Add(new ModuleWorkRequest
                        {
                            targetSlot = slot,
                            moduleToInstall = null,
                            moduleDefToReinstall = moduleDef,
                            needRemoveFirst = false,
                            removeCompleted = true
                        });
                    }
                }
            }
            else
            {
                // 整体撤销槽位冲突的其他待装模块
                CancelConflictingPendingInstalls(module, comp.Props.occupiedSlots);

                // 为每个槽位创建请求
                foreach (SlotDef slot in comp.Props.occupiedSlots)
                {
                    // 移除该槽位的现有请求
                    pendingModuleWork.RemoveAll(w => w.targetSlot == slot);
                    
                    bool hasExisting = SubjectSlots.ContainsKey(slot);
                    pendingModuleWork.Add(new ModuleWorkRequest
                    {
                        targetSlot = slot,
                        moduleToInstall = module,
                        moduleDefToReinstall = null,
                        needRemoveFirst = hasExisting,
                        removeCompleted = !hasExisting
                    });
                }
            }
            
            Log.Message($"[Exosuit] 请求安装模块: {module.LabelCap}, 保留模块: {keepModulesOnCoreReplace}");
        }

        // 请求卸载模块（由 ITab 调用）
        public void RequestRemoveModule(SlotDef slot)
        {
            if (slot == null) return;
            if (HackLocked) return;
            if (!SubjectSlots.ContainsKey(slot)) return;

            // 对接中：核心不能拆，其余从驾驶员身上拆（§2.2.1）
            CleanupInvalidPendingWork();
            Pawn docked = DockedPilot;
            if (docked != null && (slot.isCoreFrame || !Ext.CanSwapModulesDocked))
            {
                Messages.Message((slot.isCoreFrame ? "MF_DockedSwap_CoreLocked" : "MF_DockedSwap_NotSupported").Translate(), this, MessageTypeDefOf.RejectInput, false);
                return;
            }
            pendingWorkPilot = docked;

            // 移除该槽位的现有请求
            pendingModuleWork.RemoveAll(w => w.targetSlot == slot);
            
            // 如果是核心槽位，需要先卸载所有非核心模块
            if (slot.isCoreFrame)
            {
                // 清除所有现有请求
                pendingModuleWork.Clear();
                
                // 先添加所有非核心模块的卸载请求
                foreach (var kvp in occupiedSlots)
                {
                    if (kvp.Key.isCoreFrame) continue;
                    if (kvp.Value == null) continue;
                    
                    pendingModuleWork.Add(new ModuleWorkRequest
                    {
                        targetSlot = kvp.Key,
                        moduleToInstall = null,
                        needRemoveFirst = true,
                        removeCompleted = false
                    });
                }
                
                // 最后添加核心的卸载请求
                pendingModuleWork.Add(new ModuleWorkRequest
                {
                    targetSlot = slot,
                    moduleToInstall = null,
                    needRemoveFirst = true,
                    removeCompleted = false
                });
                
                Log.Message($"[Exosuit] 请求卸载核心，将先卸载 {pendingModuleWork.Count - 1} 个模块");
            }
            else
            {
                pendingModuleWork.Add(new ModuleWorkRequest
                {
                    targetSlot = slot,
                    moduleToInstall = null,
                    needRemoveFirst = true,
                    removeCompleted = false
                });
                
                Log.Message($"[Exosuit] 请求卸载槽位: {slot.label}");
            }
        }

        // 取消指定槽位的所有请求
        public void CancelPendingWork(SlotDef slot)
        {
            // 核心的拆除和更换会连带其他槽位，要整组取消
            if (slot != null && slot.isCoreFrame)
            {
                CancelAllCoreWork();
                return;
            }
            pendingModuleWork.RemoveAll(w => w.targetSlot == slot);
        }

        // 取消安装请求（通过模块）
        public void CancelPendingInstall(Thing module)
        {
            if (pendingModuleWork.Any(w => w.moduleToInstall == module && w.targetSlot != null && w.targetSlot.isCoreFrame))
            {
                CancelAllCoreWork();
                return;
            }
            pendingModuleWork.RemoveAll(w => w.moduleToInstall == module);
        }

        // 撤销与目标槽位冲突的其他待装模块全部请求
        private void CancelConflictingPendingInstalls(Thing module, List<SlotDef> targetSlots)
        {
            HashSet<Thing> conflicting = [];
            foreach (var work in pendingModuleWork)
            {
                if (work.moduleToInstall == null) continue;
                if (work.moduleToInstall == module) continue;
                if (targetSlots.Contains(work.targetSlot))
                {
                    conflicting.Add(work.moduleToInstall);
                }
            }
            if (conflicting.Count == 0) return;
            pendingModuleWork.RemoveAll(w => conflicting.Contains(w.moduleToInstall));
        }

        // 取消所有核心相关的工作
        public void CancelAllCoreWork()
        {
            pendingModuleWork.Clear();
            Log.Message("[Exosuit] 已取消所有核心工作");
        }

        // 取消卸载请求（通过槽位）- 只取消纯卸载请求
        public void CancelPendingRemove(SlotDef slot)
        {
            pendingModuleWork.RemoveAll(w => w.targetSlot == slot && w.moduleToInstall == null);
        }

        // 完成模块安装（由 JobDriver 调用）
        public void CompleteInstallModule(Thing module)
        {
            if (module == null) return;
            
            // 移除相关的工作请求（包括直接引用和 ThingDef 匹配）
            pendingModuleWork.RemoveAll(w => 
                w.moduleToInstall == module || 
                (w.moduleDefToReinstall != null && w.moduleDefToReinstall == module.def));
            
            if (!module.TryGetComp(out CompSuitModule comp)) return;

            Pawn docked = DockedPilot;
            if (docked != null)
            {
                InstallOnPilot(docked, module);
                return;
            }

            Thing converted = MechUtility.Conversion(module);
            if (converted is not Apparel a)
            {
                if (converted != null) DropModule(converted);
                return;
            }

            TryPutOnDummy(a);
            TryUpdateCache(true);

            Log.Message($"[Exosuit] 完成安装模块: {module.LabelCap}");
        }

        // 完成模块卸载（由 JobDriver 调用）
        public void CompleteRemoveModule()
        {
            CleanupInvalidPendingWork();
            var work = pendingModuleWork.FirstOrDefault(w => w.needRemoveFirst && !w.removeCompleted);
            if (work == null) return;
            
            // 执行卸载
            Pawn docked = DockedPilot;
            if (docked != null)
            {
                RemoveModulesFromPilot(docked, work.targetSlot);
            }
            else
            {
                RemoveModules(work.targetSlot, true);
            }
            
            // 标记卸载完成
            work.removeCompleted = true;
            
            // 如果是纯卸载请求（没有要安装的模块），移除这个请求
            if (work.moduleToInstall == null)
            {
                pendingModuleWork.Remove(work);
            }
            
            Log.Message($"[Exosuit] 完成卸载槽位: {work.targetSlot.label}");
        }

        // 检查模块是否在待安装队列中
        public bool IsModulePendingInstall(Thing module)
        {
            return pendingModuleWork.Any(w => w.moduleToInstall == module);
        }

        // 检查槽位是否在待卸载队列中
        public bool IsSlotPendingRemove(SlotDef slot)
        {
            return pendingModuleWork.Any(w => w.targetSlot == slot && w.needRemoveFirst && !w.removeCompleted);
        }
        
        // 检查模块是否在待卸载队列中（用于多槽位模块的显示）
        public bool IsModulePendingRemove(Thing module)
        {
            if (module == null) return false;
            // 遍历所有待卸载工作，检查目标槽位的模块是否与当前模块相同
            foreach (var work in pendingModuleWork)
            {
                if (!work.needRemoveFirst || work.removeCompleted) continue;
                if (work.targetSlot == null) continue;
                // 获取待卸载槽位的模块，检查是否与当前模块是同一个
                if (SubjectSlots.TryGetValue(work.targetSlot, out var targetModule) && targetModule == module)
                {
                    return true;
                }
            }
            return false;
        }

        // 检查槽位是否有待处理的工作（安装或卸载）
        public bool IsSlotPendingWork(SlotDef slot)
        {
            return pendingModuleWork.Any(w => IsSameSlotPosition(w.targetSlot, slot));
        }

        // 检查是否正在进行核心替换工作
        public bool IsCoreWorkInProgress()
        {
            // 如果有针对核心槽位的待处理工作，说明正在进行核心替换
            return pendingModuleWork.Any(w => w.targetSlot != null && w.targetSlot.isCoreFrame);
        }

        // 检查待安装模块是否有冲突的待卸载槽位
        public bool HasConflictingPendingRemove(Thing module)
        {
            if (module == null) return false;
            
            var work = pendingModuleWork.FirstOrDefault(w => w.moduleToInstall == module);
            if (work == null) return false;
            
            // 检查是否还有未完成的卸载
            return work.needRemoveFirst && !work.removeCompleted;
        }

        // 检查模块是否被任何整备架预留（全局检查）
        public static bool IsModuleReservedByAnyGantry(Thing module, Building_MaintenanceBay excludeBay = null)
        {
            if (module == null || module.Map == null) return false;
            
            foreach (var bay in module.Map.listerBuildings.AllBuildingsColonistOfClass<Building_MaintenanceBay>())
            {
                if (bay == excludeBay) continue;
                if (bay.IsModulePendingInstall(module)) return true;
            }
            return false;
        }

        // 计算安装指定模块后的预计载荷
        // 包括：当前载荷 + 所有待安装模块载荷 - 被替换模块载荷 + 新模块载荷
        public float CalculateProjectedLoad(Thing newModule)
        {
            Exosuit_Core core = SubjectCore;
            if (core == null) return 0f;
            
            float projected = core.DeadWeight;
            
            // 用于避免重复计算同一个模块
            HashSet<Thing> countedInstalls = [];
            HashSet<Thing> countedRemoves = [];
            
            // 加上所有待安装模块的载荷（排除当前模块，避免重复计算）
            foreach (var work in pendingModuleWork)
            {
                if (work.moduleToInstall != null && work.moduleToInstall != newModule && !countedInstalls.Contains(work.moduleToInstall))
                {
                    projected += work.moduleToInstall.GetStatValue(StatDefOf.Mass);
                    countedInstalls.Add(work.moduleToInstall);
                }
                // 如果是替换操作，减去被替换模块的载荷
                if (work.needRemoveFirst && !work.removeCompleted && SubjectSlots.TryGetValue(work.targetSlot, out var existing))
                {
                    if (!countedRemoves.Contains(existing))
                    {
                        projected -= existing.GetStatValue(StatDefOf.Mass);
                        countedRemoves.Add(existing);
                    }
                }
            }
            
            // 检查新模块是否会替换现有模块
            if (newModule.TryGetComp(out CompSuitModule comp))
            {
                var targetSlot = comp.Props.occupiedSlots?.FirstOrDefault();
                if (targetSlot != null && SubjectSlots.TryGetValue(targetSlot, out var toReplace))
                {
                    // 检查是否已经在待卸载队列中
                    if (!countedRemoves.Contains(toReplace))
                    {
                        projected -= toReplace.GetStatValue(StatDefOf.Mass);
                    }
                }
            }
            
            // 加上新模块的载荷
            projected += newModule.GetStatValue(StatDefOf.Mass);
            
            return projected;
        }

        // 获取待安装模块的净载荷变化（用于 UI 载荷条预览）
        // 返回：待安装模块载荷 - 待卸载模块载荷
        public float GetPendingLoadDelta()
        {
            float delta = 0f;
            
            // 用于避免重复计算同一个模块
            HashSet<Thing> countedInstalls = [];
            HashSet<Thing> countedRemoves = [];
            
            foreach (var work in pendingModuleWork)
            {
                // 加上待安装模块的载荷（避免重复计算占据多槽位的模块）
                if (work.moduleToInstall != null && !countedInstalls.Contains(work.moduleToInstall))
                {
                    delta += work.moduleToInstall.GetStatValue(StatDefOf.Mass);
                    countedInstalls.Add(work.moduleToInstall);
                }
                
                // 减去待卸载模块的载荷（如果还未完成卸载）
                if (work.needRemoveFirst && !work.removeCompleted && SubjectSlots.TryGetValue(work.targetSlot, out var existing))
                {
                    // 避免重复计算占据多槽位的模块
                    if (!countedRemoves.Contains(existing))
                    {
                        delta -= existing.GetStatValue(StatDefOf.Mass);
                        countedRemoves.Add(existing);
                    }
                }
            }
            
            return delta;
        }
        
        // 获取待安装模块带来的载荷上限变化（用于 UI 载荷条预览）
        public float GetPendingCapacityDelta()
        {
            float delta = 0f;
            
            HashSet<Thing> countedInstalls = [];
            HashSet<Thing> countedRemoves = [];
            
            foreach (var work in pendingModuleWork)
            {
                // 加上待安装模块的载荷上限加成
                if (work.moduleToInstall != null && !countedInstalls.Contains(work.moduleToInstall))
                {
                    delta += work.moduleToInstall.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.CarryingCapacity);
                    countedInstalls.Add(work.moduleToInstall);
                }
                
                // 减去待卸载模块的载荷上限加成（如果还未完成卸载）
                if (work.needRemoveFirst && !work.removeCompleted && SubjectSlots.TryGetValue(work.targetSlot, out var existing))
                {
                    if (!countedRemoves.Contains(existing))
                    {
                        delta -= existing.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.CarryingCapacity);
                        countedRemoves.Add(existing);
                    }
                }
            }
            
            return delta;
        }

        #endregion

        #region 私有方法

        // 清理无效的待处理工作
        private void CleanupInvalidPendingWork()
        {
            // 对接的驾驶员已经离开：他的工作全部取消（§2.2.1）
            if (pendingWorkPilot != null && pendingWorkPilot != DockedPilot)
            {
                CancelDockedWork(pendingWorkPilot);
            }
            pendingModuleWork.RemoveAll(w => 
            {
                if (w.moduleToInstall == null) return false;
                if (!w.moduleToInstall.Destroyed && w.moduleToInstall.Spawned) return false;
                
                // 模块已销毁或未生成，需要清理
                if (w.removeCompleted)
                {
                    // 卸载已完成但新模块丢失，记录警告
                    Log.Warning($"[Exosuit] 待安装模块已丢失，槽位 {w.targetSlot?.label} 的替换工作已取消");
                }
                return true;
            });
        }

        #endregion
    }
}
