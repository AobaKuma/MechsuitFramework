// 当白昼倾坠之时
using RimWorld;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using System.Linq;
using System;
using Verse.AI;
using Exosuit.HarmonyPatches;

namespace Exosuit
{
    [StaticConstructorOnStartup]
    public class Exosuit_Core : Apparel, IHealthParms
    {
        #region IHealthParms
        public float HPPercent => Health / HealthMax;

        public string PanelName => Wearer?.Name.ToStringShort + "\n" + "WG_StructurePoint".Translate();

        public string LabelHPPart => Health.ToString("F1");

        public string LabelMaxHPPart => HealthMax.ToString("F0");

        public string Tooltips => "WG_StructurePoint.Tooltip".Translate();

        public Texture2D FullShieldBarTex => fBarTex;
        public static readonly Texture2D fBarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.2f, 0.2f, 0.24f));
        public Texture2D EmptyShieldBarTex => eBarTex;
        public static readonly Texture2D eBarTex = SolidColorMaterials.NewSolidColorTexture(Color.clear);
        #endregion
        public float HealthMax => MaxHitPoints < combinedHealth ? combinedHealth : MaxHitPoints;
        public float Health
        {
            get
            {
                if(needHPRecache)
                {
                    RefreshHP();
                }
                return healthInt == -1 ? healthInt = HealthMax : healthInt;
            }
            set
            {
                value = Mathf.Clamp(value, 0, HealthMax);
                if (healthInt!=value)
                {
                    var dif = healthInt - value;
                    healthInt = value;
                    OnHealthChanged(dif);
                }
                
            }
        }
        public float HealthDamaged => HealthMax - Health;
        public bool Damaged=> HealthMax > Health;

        public ExosuitExt Extesnsion=> ext??=def.GetModExtension<ExosuitExt>();
        private ExosuitExt ext;
        public float ArmorBreakdownThreshold => Extesnsion?.minArmorBreakdownThreshold ?? 0.25f;
        public override IEnumerable<Gizmo> GetWornGizmos()
        {
            foreach (Gizmo gizmo in base.GetWornGizmos())
            {
                yield return gizmo;
            }
            yield return new Gizmo_HealthPanel(this);
            if (Wearer != null && Capabilities.Any)
            {
                foreach (CapabilityWorker w in Capabilities.Workers)
                {
                    foreach (Gizmo g in w.GetPilotGizmos(Wearer, this, Capabilities))
                    {
                        yield return g;
                    }
                }
            }
        }

        // 机体上所有模块提供的能力（§2.1），在 ModuleRecache 时重建
        public CapabilitySet Capabilities { get; } = new();

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats()
        {
            foreach (StatDrawEntry e in base.SpecialDisplayStats()) yield return e;
            // 驾驶中显示整台机体的能力，否则只显示核心自己带的
            CapabilitySet set = Capabilities;
            if (Wearer == null)
            {
                set = new CapabilitySet();
                set.Rebuild([this]);
            }
            foreach (StatDrawEntry e in set.DisplayStats()) yield return e;
        }

        public override void Notify_Equipped(Pawn pawn)
        {
            base.Notify_Equipped(pawn);
            // 龙门架假人也会经过这里，不给它加状态
            if (Extesnsion?.hediffWhilePiloting is HediffDef hediff && pawn?.health != null
                && !Building_MaintenanceBay.PawnInBuilding(pawn) && !pawn.health.hediffSet.HasHediff(hediff))
            {
                pawn.health.AddHediff(hediff);
            }
        }

        public override void Notify_Unequipped(Pawn pawn)
        {
            base.Notify_Unequipped(pawn);
            if (Extesnsion?.hediffWhilePiloting is HediffDef hediff && pawn?.health != null
                && pawn.health.hediffSet.GetFirstHediffOfDef(hediff) is Hediff h)
            {
                pawn.health.RemoveHediff(h);
            }
            // 瘫痪机体里的驾驶员离开机体后就能动了
            if (MiscDefOf.MF_FrameDisabled != null && pawn?.health?.hediffSet.GetFirstHediffOfDef(MiscDefOf.MF_FrameDisabled) is Hediff disabled)
            {
                pawn.health.RemoveHediff(disabled);
            }
        }
        // 判定伤害吸收逻辑
        public override bool CheckPreAbsorbDamage(DamageInfo dinfo)
        {
            // 冲击传导（§8.3）的伤害本来就是要打在驾驶员身上
            if (ExosuitArmorModel.passingThroughToPilot)
            {
                return false;
            }
            if (!dinfo.Def.harmsHealth)
            {
                return true;
            }
            // 优先处理护盾判定
            foreach (var a in Wearer.apparel.WornApparel)
            {
                if (a != this && a.TryGetComp(out CompShield c))
                {
                    c.PostPreApplyDamage(ref dinfo, out var absorbed);
                    if (absorbed) return true;
                }
            }
            // 穿透判定：这一击直接打到驾驶员（§8.2）
            bool drone = DroneUtility.IsDrone(Wearer);
            if (!drone && ExosuitArmorModel.RollPilotHit(this)) return false;

            // 计算护甲减伤
            float rawAmount = dinfo.Amount;
            ExosuitArmorModel.lastDeflected = false;
            float dmg = GetPostArmorDamage(ref dinfo);
            if (dmg <= 0 || ExosuitArmorModel.lastDeflected)
            {
                EffecterDefOf.Deflect_Metal_Bullet.SpawnAttached(Wearer, Wearer.MapHeld, 1f);
            }
            else
            {
                EffecterDefOf.DamageDiminished_Metal.SpawnAttached(Wearer, Wearer.MapHeld, 1f);
                if (HPPercent < 0.5f && Rand.Chance(0.25f))
                {
                    FleckMaker.ThrowMicroSparks(Wearer.DrawPos, Wearer.Map);
                    GenPlace.TryPlaceThing(ThingMaker.MakeThing(RimWorld.ThingDefOf.Filth_Fuel), Wearer.Position, Wearer.Map, ThingPlaceMode.Near);
                }
            }
            // 判定机体毁坏状态
            lastHitAmount = dmg;
            Health -= dmg;
            if (!drone) ExosuitArmorModel.TryTransferImpact(this, dinfo, rawAmount);
            // 防止爆炸伤害溢出
            return true;
        }

        // 最近一次命中扣掉的结构值，用来判定核心归零时的过量伤害（§7.4）
        protected float lastHitAmount;

        public virtual float GetPostArmorDamage(ref DamageInfo dinfo)
        {
            float amount = dinfo.Amount;
            DamageDef damageDef = dinfo.Def;
            if (damageDef.armorCategory != null && ExosuitArmorModel.BalancedActive)
            {
                float armor = this.GetStatValue(damageDef.armorCategory.armorRatingStat);
                amount = ExosuitArmorModel.ApplyBalanced(amount, armor, dinfo.ArmorPenetrationInt);
            }
            else if (damageDef.armorCategory != null)
            {
                StatDef armorRatingStat = damageDef.armorCategory.armorRatingStat;

                // 判定穿甲击穿效果
                if (Rand.Chance(0.25f) && dinfo.ArmorPenetrationInt * 2 > this.GetStatValue(armorRatingStat))
                {
                    ArmorUtility.ApplyArmor(ref amount, dinfo.ArmorPenetrationInt, this.GetStatValue(armorRatingStat)/2, null, ref damageDef, Wearer, out _);
                }
                else
                {
                    ArmorUtility.ApplyArmor(ref amount, dinfo.ArmorPenetrationInt, this.GetStatValue(armorRatingStat), null, ref damageDef, Wearer, out _);
                }
            }
            dinfo.SetAmount(amount);
            return amount;
        }
        
        #region 停放在野外时受伤（§3）

        // 停放中的机体没有穿戴者在地图上，效果与后果都以停机体的位置为准
        private Building_FieldDock parkedAt;
        private Building_FieldDock ParkedDock => parkedAt != null && !parkedAt.Destroyed && parkedAt.Core == this ? parkedAt : null;

        // 停机体受到的伤害：同一套护甲模型与模块伤害分配，没有驾驶员所以不判定穿透和冲击传导
        public void TakeParkedDamage(ref DamageInfo dinfo, Building_FieldDock dock)
        {
            if (!dinfo.Def.harmsHealth) return;
            parkedAt = dock;
            ExosuitArmorModel.lastDeflected = false;
            float dmg = GetPostArmorDamage(ref dinfo);
            EffecterDef effect = dmg <= 0f || ExosuitArmorModel.lastDeflected ? EffecterDefOf.Deflect_Metal_Bullet : EffecterDefOf.DamageDiminished_Metal;
            effect.SpawnAttached(dock, dock.Map, 1f);
            lastHitAmount = dmg;
            Health -= dmg;
        }

        private void DisableParkedFrame(Building_FieldDock dock)
        {
            Map map = dock.Map;
            IntVec3 pos = dock.Position;
            NotifyFrameDisabled();

            DisabledFrame frame = DisabledFrame.Make(dock.Faction);
            dock.BeginResolve();
            foreach (Apparel a in dock.DummyModules)
            {
                frame.AddModule(a);
            }
            dock.Destroy(DestroyMode.Vanish);
            GenPlace.TryPlaceThing(frame, pos, map, ThingPlaceMode.Near);
            frame.Notify_Created();
            if (frame.originFaction == Faction.OfPlayer)
            {
                Messages.Message("MF_ParkedFrameDisabledMessage".Translate(LabelNoParenthesisCap), frame, MessageTypeDefOf.NegativeEvent);
            }
        }

        private void DestroyParkedFrame(Building_FieldDock dock)
        {
            Map map = dock.Map;
            IntVec3 pos = dock.Position;
            // 先标记，避免自己的爆炸再打到停机体
            dock.BeginResolve();
            PreDestroyParked(pos, map);

            Building_Wreckage wreckage = MakeWreckage(dock.Faction);
            List<Apparel> parts = dock.DummyModules;
            NotifyExosuitDestroyed(parts, wreckage);
            foreach (Apparel a in parts)
            {
                MoveIntoWreckage(a, wreckage);
            }
            dock.Destroy(DestroyMode.Vanish);
            GenPlace.TryPlaceThing(wreckage, pos, map, ThingPlaceMode.Near);
            if (wreckage.Faction == Faction.OfPlayer)
            {
                Messages.Message("MF_ParkedFrameDestroyedMessage".Translate(LabelNoParenthesisCap), wreckage, MessageTypeDefOf.NegativeEvent);
            }
        }

        // 停放中被击毁时的爆炸，默认和驾驶中相同
        public virtual void PreDestroyParked(IntVec3 pos, Map map)
        {
            GenExplosion.DoExplosion(pos, map, 5, DefDatabase<DamageDef>.GetNamed("Bomb"), null, 5);
        }

        #endregion

        // 重算模组缓存数据
        public void ModuleRecache()
        {
            modules.Clear();
            // 读档或转移途中可能暂时没有穿戴者
            if (Wearer?.apparel != null)
            {
                modules.AddRangeWhereFast(Wearer.apparel.WornApparel, a=>a.HasComp<CompSuitModule>());
            }

            RefreshHP();
            RefreshCapacity();
            bool assisted = CapabilityWorker_MobilityAssist.Provides(Capabilities);
            Capabilities.Rebuild(modules);
            // 得到或失去行动辅助：驾驶员起身或倒地
            if (assisted || CapabilityWorker_MobilityAssist.Provides(Capabilities)) MobilityAssistUtility.RefreshPilot(Wearer);
        }
        public bool RefreshHP()
        {
            healthInt = 0f;
            combinedHealth = 0f;
            foreach (Thing t in modules)
            {
                if (t.TryGetComp<CompSuitModule>(out var wc))
                {
                    combinedHealth += wc.MaxHP;
                    healthInt += wc.HP;
                }
            }
            // 重算完成后清除脏标记，否则每次读取 Health 都会重复 RefreshHP
            needHPRecache = false;
            return true;
        }
        // 结构值耗尽时是否直接击毁成残骸，而不是瘫痪；overflow 是机体吃不下的伤害
        private bool DestroyedWhenDepleted(float overflow)
        {
            ExosuitSettings settings = ExosuitSettings.Instance;
            if (!settings.enableModuleWreck || settings.coreZeroBehavior == CoreZeroBehavior.Destroy) return true;
            int coreMax = this.GetComp<CompSuitModule>()?.MaxHP ?? 0;
            return overflow >= coreMax * settings.overkillThreshold;
        }

        public virtual void OnHealthChanged(float amount)
        {
            float overflow = Mathf.Max(0f, lastHitAmount - amount);
            lastHitAmount = 0f;
            if (Health == 0)
            {
                // 整台机体的结构值耗尽，核心必然归零：和只有核心归零时用同一套规则（§7.4）
                if (DestroyedWhenDepleted(overflow))
                {
                    ExosuitDestory();
                    return;
                }
                // Health 有小数，模块是整数：以模块实际剩余的总和为准，避免留下打不死的机体
                amount = Mathf.Max(amount, modules.Sum(m => m.TryGetComp<CompSuitModule>()?.HP ?? 0));
            }
            if (amount > 0)
            {
                LongEventHandler.ExecuteWhenFinished(()=>ApplyDamageToModules(amount));
            }
        }
        protected virtual void ApplyDamageToModules(float amount)
        {
            // 只分给还能扣血的模块：已完全损坏的不再分摊，溢出的伤害转给其他模块（§7.1）
            List<CompSuitModule> pool = [];
            foreach (var module in modules)
            {
                if (module.TryGetComp<CompSuitModule>(out var c) && !c.Wrecked && c.HP > c.DamageFloor)
                {
                    pool.Add(c);
                }
            }
            int remaining = GenMath.RoundRandom(amount);
            List<CompSuitModule> wrecked = null;
            CompSuitModule coreComp = null;
            int coreOverflow = 0;
            while (remaining > 0 && pool.Count > 0)
            {
                CompSuitModule comp = pool.RandomElement();
                int before = comp.HP;
                int dealt = Mathf.Min(before - comp.DamageFloor, remaining);
                remaining -= dealt;
                comp.HP = before - dealt;
                if (comp.HP > comp.DamageFloor) continue;

                pool.Remove(comp);
                if (comp.HP > 0) continue;
                // 归零 → 完全损坏
                comp.SetWrecked(true);
                if (comp.parent == this)
                {
                    coreComp = comp;
                    // 让核心归零的那一击里，核心吃不下的部分
                    coreOverflow = remaining;
                }
                else
                {
                    (wrecked ??= []).Add(comp);
                }
            }

            if (wrecked != null)
            {
                foreach (CompSuitModule comp in wrecked)
                {
                    OnModuleWrecked(comp);
                }
                ModuleRecache();
            }

            if (coreComp != null)
            {
                OnModuleWrecked(coreComp);
                ExosuitSettings settings = ExosuitSettings.Instance;
                bool overkill = coreOverflow >= coreComp.MaxHP * settings.overkillThreshold;
                if (settings.coreZeroBehavior == CoreZeroBehavior.Destroy || overkill)
                {
                    ExosuitDestory();
                }
                else
                {
                    DisableFrame();
                }
            }
        }

        // 单个模块进入完全损坏：卸下它的武器、通知内容模组、提示玩家
        protected virtual void OnModuleWrecked(CompSuitModule comp)
        {
            Pawn pilot = Wearer;
            ThingWithComps module = comp.parent;
            if (pilot?.equipment?.Primary is ThingWithComps primary
                && module.TryGetComp(out CompModuleWeapon weaponComp) && weaponComp.Weapon == primary)
            {
                pilot.equipment.Remove(primary);
            }
            foreach (ThingComp c in module.AllComps)
            {
                if (c is IModuleWreckHandler handler)
                {
                    try { handler.OnModuleWrecked(this); }
                    catch (Exception e) { Log.Error($"[Exosuit] {c.GetType().Name}.OnModuleWrecked failed: {e}"); }
                }
            }
            ExosuitEvents.NotifyModuleWrecked(module, this);
            if (pilot != null && pilot.Faction == Faction.OfPlayer && pilot.Spawned)
            {
                Messages.Message("MF_ModuleWreckedMessage".Translate(pilot.LabelShort, module.LabelNoParenthesisCap),
                    pilot, MessageTypeDefOf.NegativeEvent);
                FleckMaker.ThrowMicroSparks(pilot.DrawPos, pilot.Map);
                FleckMaker.ThrowSmoke(pilot.DrawPos, pilot.Map, 1f);
            }
        }

        // 核心归零（§7.4）：一般驾驶员弹出，机体变成可以拖回龙门架的瘫痪机体；
        // 永久锁定的驾驶员弹不出来，留在机体内倒地。
        public virtual void DisableFrame()
        {
            if (ParkedDock is Building_FieldDock dock)
            {
                DisableParkedFrame(dock);
                return;
            }
            Pawn pilot = Wearer;
            if (pilot == null) return;
            Map map = pilot.MapHeld;
            IntVec3 pos = pilot.PositionHeld;
            NotifyFrameDisabled();

            // 不在地图上（例如商队）时没有地方放瘫痪机体，维持穿着并倒地
            DisabledFrame frame = map != null ? DisabledFrame.Make(pilot.Faction) : null;
            bool ejected = frame != null && MechUtility.EjectPilot(pilot, EjectReason.CoreDisabled, a => frame.AddModule(a));
            if (ejected)
            {
                GenPlace.TryPlaceThing(frame, pos, map, ThingPlaceMode.Near);
                frame.Notify_Created();
                bool drone = DroneUtility.IsDrone(pilot);
                if (pilot.Faction == Faction.OfPlayer)
                {
                    Messages.Message((drone ? "MF_DroneDisabledMessage" : "MF_FrameDisabledMessage").Translate(pilot.LabelShort), frame, MessageTypeDefOf.NegativeEvent);
                }
                if (drone) DroneUtility.Discard(pilot);
                return;
            }
            frame?.DiscardEmpty();
            // 核心已经损坏：重算能力，行动辅助从这里开始失效
            ModuleRecache();
            if (MiscDefOf.MF_FrameDisabled != null && pilot.health != null && !pilot.health.hediffSet.HasHediff(MiscDefOf.MF_FrameDisabled))
            {
                pilot.health.AddHediff(MiscDefOf.MF_FrameDisabled);
            }
            if (pilot.Faction == Faction.OfPlayer)
            {
                Messages.Message("MF_FrameDisabledLockedMessage".Translate(pilot.LabelShort), pilot, MessageTypeDefOf.NegativeEvent);
            }
        }

        private void NotifyFrameDisabled()
        {
            foreach (Thing m in modules.ToList())
            {
                if (m is not ThingWithComps twc) continue;
                foreach (ThingComp c in twc.AllComps)
                {
                    if (c is IModuleWreckHandler handler)
                    {
                        try { handler.OnFrameDisabled(this); }
                        catch (Exception e) { Log.Error($"[Exosuit] {c.GetType().Name}.OnFrameDisabled failed: {e}"); }
                    }
                }
            }
            ExosuitEvents.NotifyFrameDisabled(this);
        }

        //默认爆炸
        public virtual void PreDestroy(){
            GenExplosion.DoExplosion(Wearer.Position, Wearer.Map, 5, DefDatabase<DamageDef>.GetNamed("Bomb"), null, 5);
        }
        // 执行机兵毁坏逻辑
        public void ExosuitDestory()
        {
            if (ParkedDock is Building_FieldDock dock)
            {
                DestroyParkedFrame(dock);
                return;
            }
            PreDestroy();

            Pawn pilot = Wearer;
            Building_Wreckage wreckage = MakeWreckage(pilot.Faction);

            Map map = pilot.Map;
            IntVec3 pos = pilot.Position;
            bool drone = DroneUtility.IsDrone(pilot);
            GenPlace.TryPlaceThing(wreckage, pos, map, ThingPlaceMode.Near);
            pilot.DeSpawnOrDeselect();
            // 无人机里没有人，残骸只装模块
            if (!drone) wreckage.SetContained(pilot);

            NotifyExosuitDestroyed(modules, wreckage);

            // 驾驶员留在残骸里；核心毁掉，其余模块各有 25% 机率留在残骸中
            MechUtility.EjectPilot(pilot, EjectReason.Destroyed, a => MoveIntoWreckage(a, wreckage), new EjectOptions { placePilot = false });
            if (drone) DroneUtility.Discard(pilot, pos, map);
        }

        private Building_Wreckage MakeWreckage(Faction faction)
        {
            Thing building = ThingMaker.MakeThing(Extesnsion?.wreckageOverride ?? ThingDefOf.MF_Building_Wreckage);
            if (building is not Building_Wreckage wreckage)
            {
                Log.Warning($"ThingDef: {Extesnsion?.wreckageOverride} is not an acceptable type of Building_Wreckage, fallback to default");
                wreckage = (Building_Wreckage)ThingMaker.MakeThing(ThingDefOf.MF_Building_Wreckage);
            }
            wreckage.SetFactionDirect(faction);
            wreckage.Rotation = Rot4.Random;
            return wreckage;
        }

        // 处理组件毁坏逻辑
        private void NotifyExosuitDestroyed(IEnumerable<Thing> parts, Building_Wreckage wreckage)
        {
            foreach (var m in parts)
            {
                if (m == this || m is not ThingWithComps twc) continue;
                foreach (var comp in twc.AllComps)
                {
                    if (comp is IExosuitDestructionHandler handler)
                    {
                        handler.OnExosuitDestroyed(wreckage);
                    }
                }
            }

        }

        private void MoveIntoWreckage(Apparel a, Building_Wreckage wreckage)
        {
            // 武器架上的武器留在残骸里，拆除残骸时取回
            if (CompWeaponRack.TakeStoredFrom(a) is Thing racked) wreckage.moduleContainer.Add(racked);
            if (a == this || !Rand.Chance(0.25f))
            {
                if (!a.Destroyed) a.Destroy();
                return;
            }
            // 已完全损坏的改成回收原料，残骸没有执行者，用固定倍率 ×1（§7.2）
            if (a.IsWreckedModule())
            {
                wreckage.moduleContainer.AddRange(MechUtility.Salvage(a));
                return;
            }
            a.HitPoints = 1;
            Thing item = MechUtility.Conversion(a);
            if (item != null) wreckage.moduleContainer.Add(item);
        }

        public virtual void PostDestroy(){ }
        
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref combinedHealth, "healthMax", -1f);
            Scribe_Values.Look(ref healthInt, "healthInt", -1f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                ModuleRecache();
            }
        }

        private float combinedHealth = -1;
        private float healthInt = -1;
        public List<Thing> modules = [];

        protected bool needHPRecache = false;
        public void SetHPDirty() {
            if(!needHPRecache)
            {
                needHPRecache = true;
            }
        }
        public bool Overload => Capacity < DeadWeight;
        public float Capacity { get; protected set; }
        public float DeadWeight { get; protected set; }

        public void RefreshCapacity()
        {
            DeadWeight=0f;
            Capacity=0f;
            modules.ForEach(m => {
                if (m.IsModule(out CompSuitModule comp))
                {
                    // 完全损坏的模块不提供载重，但质量照算（§7.1）
                    if (!comp.Wrecked)
                    {
                        Capacity += m.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.CarryingCapacity);
                    }
                    DeadWeight += m.GetStatValue(StatDefOf.Mass);
                }
            });
        }
    
    }
}
