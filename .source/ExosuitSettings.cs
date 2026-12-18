using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    public enum ArmorMode
    {
        Original,   // 框架原始：沿用原版护甲公式，低结构值才有固定机率伤到驾驶员
        Balanced,   // 均衡（§8.2）
    }

    public enum CoreZeroBehavior
    {
        Disable,    // 核心归零时瘫痪，可拖回（§7.4）
        Destroy,    // 旧行为：直接击毁成残骸
    }

    public enum EnemyFrameCapture
    {
        Forbidden,      // 只能原地拆解回收
        HackRequired,   // 拖回后要破解才能用
        Free,           // 和我方瘫痪机体相同
    }

    // 框架的 Mod 设定（§2.4）。全域值，不跟存档走；多人游戏时所有玩家必须一致。
    public class ExosuitSettings : ModSettings
    {
        public static ExosuitSettings Instance { get; internal set; } = new();

        // 停机与登机
        public bool autoUndockWhenDone = true;
        public bool autoDockForTreatment = true;

        // 战斗平衡（§8，只作用于原版战斗）
        public ArmorMode armorMode = ArmorMode.Balanced;
        public float armorEffectiveness = 0.8f;
        public float maxDeflectChance = 0.5f;
        public float minStructureWear = 0.1f;
        public float pilotPenetrationMax = 0.35f;
        public float impactTransfer = 0.1f;
        public float structureMultiplier = 1f;

        // 模块损毁与卤获（§7）
        public bool enableModuleWreck = true;
        public CoreZeroBehavior coreZeroBehavior = CoreZeroBehavior.Disable;
        public float overkillThreshold = 0.5f;
        public EnemyFrameCapture enemyFrameCapture = EnemyFrameCapture.HackRequired;
        public float captureSelfDestructChance = 0.25f;

        // 停放在野外的机体（§3）：敌人夺取的机率（每个敌人对每台机体掷一次）、会注意到的距离、上锁后的破解时间倍率
        public float fieldSeizeChance = 0.35f;
        public float fieldSeizeDistance = 25f;
        public float lockHackMultiplier = 4f;

        // 无人机（§6.4）：返航门槛的默认值、威胁解除后多久返航、守备半径。每台无人机可以另外设定
        public float droneReturnStructure = 0.4f;
        public float droneReturnFuel = 0.2f;
        public bool droneReturnOutOfAmmo = true;
        public int droneAlertStandDownTicks = 2500;
        public float droneGuardRadius = 25f;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref autoUndockWhenDone, "autoUndockWhenDone", true);
            Scribe_Values.Look(ref autoDockForTreatment, "autoDockForTreatment", true);

            Scribe_Values.Look(ref armorMode, "armorMode", ArmorMode.Balanced);
            Scribe_Values.Look(ref armorEffectiveness, "armorEffectiveness", 0.8f);
            Scribe_Values.Look(ref maxDeflectChance, "maxDeflectChance", 0.5f);
            Scribe_Values.Look(ref minStructureWear, "minStructureWear", 0.1f);
            Scribe_Values.Look(ref pilotPenetrationMax, "pilotPenetrationMax", 0.35f);
            Scribe_Values.Look(ref impactTransfer, "impactTransfer", 0.1f);
            Scribe_Values.Look(ref structureMultiplier, "structureMultiplier", 1f);

            Scribe_Values.Look(ref enableModuleWreck, "enableModuleWreck", true);
            Scribe_Values.Look(ref coreZeroBehavior, "coreZeroBehavior", CoreZeroBehavior.Disable);
            Scribe_Values.Look(ref overkillThreshold, "overkillThreshold", 0.5f);
            Scribe_Values.Look(ref enemyFrameCapture, "enemyFrameCapture", EnemyFrameCapture.HackRequired);
            Scribe_Values.Look(ref captureSelfDestructChance, "captureSelfDestructChance", 0.25f);

            Scribe_Values.Look(ref fieldSeizeChance, "fieldSeizeChance", 0.35f);
            Scribe_Values.Look(ref fieldSeizeDistance, "fieldSeizeDistance", 25f);
            Scribe_Values.Look(ref lockHackMultiplier, "lockHackMultiplier", 4f);

            Scribe_Values.Look(ref droneReturnStructure, "droneReturnStructure", 0.4f);
            Scribe_Values.Look(ref droneReturnFuel, "droneReturnFuel", 0.2f);
            Scribe_Values.Look(ref droneReturnOutOfAmmo, "droneReturnOutOfAmmo", true);
            Scribe_Values.Look(ref droneAlertStandDownTicks, "droneAlertStandDownTicks", 2500);
            Scribe_Values.Look(ref droneGuardRadius, "droneGuardRadius", 25f);
        }

        public void ResetBalancedDefaults()
        {
            armorMode = ArmorMode.Balanced;
            armorEffectiveness = 0.8f;
            maxDeflectChance = 0.5f;
            minStructureWear = 0.1f;
            pilotPenetrationMax = 0.35f;
            impactTransfer = 0.1f;
            structureMultiplier = 1f;
        }

        // 关闭设定视窗时呼叫：结构值倍率改变后，让游戏中的机体重算结构值（模块会按比例换算，不会扣血或补血）
        public static void ApplyRuntimeChanges()
        {
            if (Current.Game == null) return;
            HashSet<Exosuit_Core> cores = [];
            foreach (Map map in Find.Maps)
            {
                foreach (Pawn p in map.mapPawns.AllPawns)
                {
                    if (p.TryGetExosuitCore(out Exosuit_Core core)) cores.Add(core);
                }
            }
            foreach (Pawn p in Find.WorldPawns.AllPawnsAlive)
            {
                if (p.TryGetExosuitCore(out Exosuit_Core core)) cores.Add(core);
            }
            foreach (Pawn dummy in Building_MaintenanceBay.pawnsInBuilding)
            {
                if (dummy != null && !dummy.Destroyed && dummy.TryGetExosuitCore(out Exosuit_Core core)) cores.Add(core);
            }
            foreach (Exosuit_Core core in cores)
            {
                core.ModuleRecache();
            }
        }

        #region 设定视窗

        private class Tab
        {
            public string labelKey;
            public Action<Listing_Standard> draw;
        }

        private static readonly List<Tab> tabs =
        [
            new Tab { labelKey = "MF_Settings_Tab_Docking", draw = DrawDockingTab },
            new Tab { labelKey = "MF_Settings_Tab_Combat", draw = DrawCombatTab },
            new Tab { labelKey = "MF_Settings_Tab_Damage", draw = DrawDamageTab },
            new Tab { labelKey = "MF_Settings_Tab_Unmanned", draw = DrawUnmannedTab },
        ];

        private static int currentTab;
        private static Vector2 scroll;
        private static float lastHeight = 400f;

        public void DoWindowContents(Rect inRect)
        {
            Rect contentRect = inRect;
            if (tabs.Count > 1)
            {
                List<TabRecord> records = [];
                for (int i = 0; i < tabs.Count; i++)
                {
                    int index = i;
                    records.Add(new TabRecord(tabs[i].labelKey.Translate(), () => currentTab = index, currentTab == index));
                }
                contentRect.yMin += TabDrawer.TabHeight;
                TabDrawer.DrawTabs(contentRect, records);
            }
            currentTab = Mathf.Clamp(currentTab, 0, tabs.Count - 1);

            Rect viewRect = new(0f, 0f, contentRect.width - 16f, lastHeight);
            Widgets.BeginScrollView(contentRect, ref scroll, viewRect);
            Listing_Standard listing = new();
            listing.Begin(viewRect);
            if (tabs.Count == 1)
            {
                Text.Font = GameFont.Medium;
                listing.Label(tabs[0].labelKey.Translate());
                Text.Font = GameFont.Small;
                listing.GapLine();
            }
            tabs[currentTab].draw(listing);
            listing.Gap();
            listing.Label("MF_Settings_MultiplayerNote".Translate());
            lastHeight = listing.CurHeight + 12f;
            listing.End();
            Widgets.EndScrollView();
        }

        private static void DrawDockingTab(Listing_Standard listing)
        {
            listing.CheckboxLabeled("MF_Settings_AutoUndock".Translate(), ref Instance.autoUndockWhenDone, "MF_Settings_AutoUndock_Desc".Translate());
            listing.CheckboxLabeled("MF_Settings_AutoDockTreatment".Translate(), ref Instance.autoDockForTreatment, "MF_Settings_AutoDockTreatment_Desc".Translate());
            listing.GapLine();
            listing.Label("MF_Settings_FieldDock_Title".Translate());
            Slider(listing, "MF_Settings_FieldSeizeChance", ref Instance.fieldSeizeChance, 0f, 1f);
            Instance.fieldSeizeDistance = Mathf.Round(listing.SliderLabeled("MF_Settings_FieldSeizeDistance".Translate(Instance.fieldSeizeDistance.ToString("F0")),
                Instance.fieldSeizeDistance, 5f, 60f, 0.6f, "MF_Settings_FieldSeizeDistance_Desc".Translate()));
            Slider(listing, "MF_Settings_LockHackMultiplier", ref Instance.lockHackMultiplier, 1f, 15f, percent: false);
        }

        private static void DrawUnmannedTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance;
            listing.Label("MF_Settings_Drone_Intro".Translate());
            listing.GapLine();
            Slider(listing, "MF_Settings_DroneReturnStructure", ref s.droneReturnStructure, 0f, 0.95f);
            Slider(listing, "MF_Settings_DroneReturnFuel", ref s.droneReturnFuel, 0f, 0.95f);
            listing.CheckboxLabeled("MF_Settings_DroneReturnAmmo".Translate(), ref s.droneReturnOutOfAmmo, "MF_Settings_DroneReturnAmmo_Desc".Translate());
            s.droneGuardRadius = Mathf.Round(listing.SliderLabeled("MF_Settings_DroneGuardRadius".Translate(s.droneGuardRadius.ToString("F0")),
                s.droneGuardRadius, 5f, 55f, 0.6f, "MF_Settings_DroneGuardRadius_Desc".Translate()));
            listing.GapLine();
            float hours = listing.SliderLabeled("MF_Settings_DroneStandDown".Translate((s.droneAlertStandDownTicks / 2500f).ToString("0.0")),
                s.droneAlertStandDownTicks / 2500f, 0.2f, 12f, 0.6f, "MF_Settings_DroneStandDown_Desc".Translate());
            s.droneAlertStandDownTicks = Mathf.RoundToInt(hours * 10f) * 250;
        }

        private static void Slider(Listing_Standard listing, string key, ref float value, float min, float max, bool percent = true)
        {
            string shown = percent ? value.ToStringPercent() : value.ToString("0.00");
            value = listing.SliderLabeled(key.Translate(shown), value, min, max, 0.6f, (key + "_Desc").Translate());
            value = Mathf.Round(value * 100f) / 100f;
        }

        private static void DrawCombatTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance;
            bool ce = ExosuitArmorModel.CombatExtendedActive;
            listing.Label("MF_Settings_Combat_Intro".Translate());
            if (ce)
            {
                GUI.color = ColorLibrary.RedReadable;
                listing.Label("MF_Settings_Combat_CEActive".Translate());
                GUI.color = Color.white;
            }
            listing.GapLine();

            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && !ce;

            if (listing.RadioButton("MF_ArmorMode_Balanced".Translate(), s.armorMode == ArmorMode.Balanced, 0f, "MF_ArmorMode_Balanced_Desc".Translate()))
            {
                s.armorMode = ArmorMode.Balanced;
            }
            if (listing.RadioButton("MF_ArmorMode_Original".Translate(), s.armorMode == ArmorMode.Original, 0f, "MF_ArmorMode_Original_Desc".Translate()))
            {
                s.armorMode = ArmorMode.Original;
            }
            listing.Gap(6f);

            bool balanced = s.armorMode == ArmorMode.Balanced;
            GUI.enabled = wasEnabled && !ce && balanced;
            Slider(listing, "MF_Settings_ArmorEffectiveness", ref s.armorEffectiveness, 0.5f, 1f);
            Slider(listing, "MF_Settings_MaxDeflect", ref s.maxDeflectChance, 0f, 1f);
            Slider(listing, "MF_Settings_MinWear", ref s.minStructureWear, 0f, 0.3f);
            Slider(listing, "MF_Settings_PilotPenetration", ref s.pilotPenetrationMax, 0f, 0.6f);
            Slider(listing, "MF_Settings_ImpactTransfer", ref s.impactTransfer, 0f, 0.3f);
            GUI.enabled = wasEnabled && !ce;
            Slider(listing, "MF_Settings_StructureMultiplier", ref s.structureMultiplier, 0.5f, 2f, percent: false);

            listing.Gap(6f);
            Rect buttons = listing.GetRect(30f);
            if (Widgets.ButtonText(buttons.LeftHalf().ContractedBy(2f), "MF_Settings_ResetOriginal".Translate()))
            {
                s.armorMode = ArmorMode.Original;
            }
            if (Widgets.ButtonText(buttons.RightHalf().ContractedBy(2f), "MF_Settings_ResetBalanced".Translate()))
            {
                s.ResetBalancedDefaults();
            }
            GUI.enabled = wasEnabled;

            listing.GapLine();
            listing.Label("MF_Settings_PreviewTitle".Translate());
            DrawPreviewTable(listing);
        }

        // 预览表：常见的护甲 / 穿甲组合在两种模式下的无伤、减半、全伤机率和期望结构伤害
        private static readonly (float armor, float pen)[] previewRows =
        [
            (1.0f, 0.15f), (1.0f, 0.35f), (1.6f, 0.15f), (1.6f, 0.35f), (1.6f, 0.6f), (2.2f, 0.15f), (2.2f, 0.35f), (2.2f, 0.6f),
        ];

        private static void DrawPreviewTable(Listing_Standard listing)
        {
            const float rowH = 22f;
            string[] headers =
            [
                "MF_Preview_Armor".Translate(), "MF_Preview_AP".Translate(),
                "MF_Preview_Original".Translate() + " " + "MF_Preview_Odds".Translate(), "MF_Preview_Expected".Translate(),
                "MF_Preview_Balanced".Translate() + " " + "MF_Preview_Odds".Translate(), "MF_Preview_Expected".Translate(),
            ];
            float[] widths = [0.1f, 0.1f, 0.25f, 0.15f, 0.25f, 0.15f];
            Rect header = listing.GetRect(rowH);
            DrawRow(header, headers, widths, true);
            foreach ((float armor, float pen) in previewRows)
            {
                ArmorOdds o = ExosuitArmorModel.OriginalOdds(armor, pen);
                ArmorOdds b = ExosuitArmorModel.BalancedOdds(armor, pen);
                string[] cells =
                [
                    armor.ToStringPercent(), pen.ToStringPercent(),
                    o.ToShortString(), o.ExpectedFraction(0f).ToStringPercent(),
                    b.ToShortString(), b.ExpectedFraction(Instance.minStructureWear).ToStringPercent(),
                ];
                DrawRow(listing.GetRect(rowH), cells, widths, false);
            }
            listing.Label("MF_Preview_Legend".Translate());
        }

        private static void DrawRow(Rect rect, string[] cells, float[] widths, bool header)
        {
            if (header) Widgets.DrawLightHighlight(rect);
            float x = rect.x;
            using (new TextBlock(GameFont.Tiny, TextAnchor.MiddleCenter))
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    float w = rect.width * widths[i];
                    Widgets.Label(new Rect(x, rect.y, w, rect.height), cells[i]);
                    x += w;
                }
            }
        }

        private static void DrawDamageTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance;
            listing.CheckboxLabeled("MF_Settings_EnableWreck".Translate(), ref s.enableModuleWreck, "MF_Settings_EnableWreck_Desc".Translate());
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && s.enableModuleWreck;

            listing.Gap(6f);
            listing.Label("MF_Settings_CoreZero".Translate());
            if (listing.RadioButton("MF_CoreZero_Disable".Translate(), s.coreZeroBehavior == CoreZeroBehavior.Disable, 12f, "MF_CoreZero_Disable_Desc".Translate()))
            {
                s.coreZeroBehavior = CoreZeroBehavior.Disable;
            }
            if (listing.RadioButton("MF_CoreZero_Destroy".Translate(), s.coreZeroBehavior == CoreZeroBehavior.Destroy, 12f, "MF_CoreZero_Destroy_Desc".Translate()))
            {
                s.coreZeroBehavior = CoreZeroBehavior.Destroy;
            }
            Slider(listing, "MF_Settings_Overkill", ref s.overkillThreshold, 0.1f, 2f);

            listing.Gap(6f);
            listing.Label("MF_Settings_EnemyCapture".Translate());
            foreach (EnemyFrameCapture mode in Enum.GetValues(typeof(EnemyFrameCapture)))
            {
                string key = "MF_EnemyCapture_" + mode;
                if (listing.RadioButton(key.Translate(), s.enemyFrameCapture == mode, 12f, (key + "_Desc").Translate()))
                {
                    s.enemyFrameCapture = mode;
                }
            }
            GUI.enabled = wasEnabled && s.enableModuleWreck && s.enemyFrameCapture == EnemyFrameCapture.HackRequired;
            Slider(listing, "MF_Settings_SelfDestruct", ref s.captureSelfDestructChance, 0f, 1f);
            GUI.enabled = wasEnabled;
        }

        #endregion
    }
}
