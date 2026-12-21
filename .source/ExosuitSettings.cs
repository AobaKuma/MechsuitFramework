using System;
using System.Collections.Generic;
using Multiplayer.API;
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

        // 默认值只写在栏位初始值，这里拿一份来比对与还原
        private static readonly ExosuitSettings defaults = new();

        private class Tab
        {
            public string labelKey;
            public Action<Listing_Standard> draw;
            public Action reset;
            public Func<bool> changed;
            public float height = 400f;
        }

        private static readonly List<Tab> tabs =
        [
            new Tab { labelKey = "MF_Settings_Tab_Docking", draw = DrawDockingTab, reset = ResetDocking, changed = DockingChanged },
            new Tab { labelKey = "MF_Settings_Tab_Combat", draw = DrawCombatTab, reset = ResetCombat, changed = CombatChanged },
            new Tab { labelKey = "MF_Settings_Tab_Damage", draw = DrawDamageTab, reset = ResetDamage, changed = DamageChanged },
            new Tab { labelKey = "MF_Settings_Tab_Unmanned", draw = DrawUnmannedTab, reset = ResetUnmanned, changed = UnmannedChanged },
        ];

        private static int currentTab;
        private static Vector2 scroll;

        private const float FooterHeight = 36f;
        private const float ResetButtonSize = 24f;
        private const float OptionIndent = 12f;

        public void DoWindowContents(Rect inRect)
        {
            currentTab = Mathf.Clamp(currentTab, 0, tabs.Count - 1);
            Rect contentRect = inRect;
            contentRect.yMin += TabDrawer.TabHeight;
            contentRect.yMax -= FooterHeight;
            List<TabRecord> records = [];
            for (int i = 0; i < tabs.Count; i++)
            {
                int index = i;
                records.Add(new TabRecord(tabs[i].labelKey.Translate(), () =>
                {
                    currentTab = index;
                    scroll = Vector2.zero;
                }, currentTab == index));
            }
            Widgets.DrawMenuSection(contentRect);
            TabDrawer.DrawTabs(contentRect, records);

            Tab tab = tabs[currentTab];
            Rect outRect = contentRect.ContractedBy(12f);
            Rect viewRect = new(0f, 0f, outRect.width - 20f, Mathf.Max(tab.height, outRect.height));
            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            // 一定要限制成单栏：内容比 viewRect 高时 Listing 会自动换到画面外的下一栏，量到的高度也会跟着变小，整页就空白了
            Listing_Standard listing = new() { maxOneColumn = true };
            listing.Begin(viewRect);
            tab.draw(listing);
            tab.height = listing.CurHeight + 4f;
            listing.End();
            Widgets.EndScrollView();

            DrawFooter(new Rect(inRect.x, contentRect.yMax + 6f, inRect.width, FooterHeight - 6f), tab);
        }

        private static void DrawFooter(Rect rect, Tab tab)
        {
            Rect button = rect.RightPartPixels(220f);
            if (tab.changed() && Widgets.ButtonText(button, "MF_Settings_ResetTab".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("MF_Settings_ResetTab_Confirm".Translate(tab.labelKey.Translate()), tab.reset, destructive: true));
            }
            if (!MP.enabled) return;
            using (new TextBlock(TextAnchor.MiddleLeft))
            {
                Widgets.Label(new Rect(rect.x, rect.y, button.x - rect.x - 10f, rect.height), "MF_Settings_MultiplayerNote".Translate());
            }
        }

        #region 共用列

        private static void Section(Listing_Standard listing, string key, bool first = false)
        {
            if (!first) listing.Gap(14f);
            string label = key.Translate().ToString().TrimEnd(':', '：', ' ');
            Rect rect = listing.GetRect(Text.CalcHeight(label, listing.ColumnWidth));
            using (new TextBlock(TextAnchor.MiddleLeft, ColoredText.TipSectionTitleColor))
            {
                Widgets.Label(rect, label);
            }
            listing.GapLine(6f);
            listing.Gap(4f);
        }

        private static void Note(Listing_Standard listing, string text, Color color)
        {
            Rect rect = listing.GetRect(Text.CalcHeight(text, listing.ColumnWidth));
            using (new TextBlock(TextAnchor.UpperLeft, color))
            {
                Widgets.Label(rect, text);
            }
            listing.Gap(6f);
        }

        // 改过的项目右侧会出现还原按钮
        private static bool ResetButton(Rect row, bool changed, string defaultText)
        {
            if (!changed) return false;
            Rect rect = new(row.xMax - ResetButtonSize, row.y + (row.height - ResetButtonSize) / 2f, ResetButtonSize, ResetButtonSize);
            TooltipHandler.TipRegion(rect, "MF_Settings_ResetOne".Translate(defaultText));
            return Widgets.ButtonImage(rect.ContractedBy(3f), TexUI.RotLeftTex);
        }

        private static Rect Row(Listing_Standard listing, string label, float labelWidth, string tip)
        {
            Rect row = listing.GetRect(Mathf.Max(30f, Text.CalcHeight(label, labelWidth)));
            Widgets.DrawHighlightIfMouseover(row);
            TooltipHandler.TipRegion(new Rect(row.x, row.y, row.width - ResetButtonSize, row.height), tip);
            listing.Gap(2f);
            return row;
        }

        private static void Check(Listing_Standard listing, string key, ref bool value, bool defaultValue)
        {
            string label = key.Translate();
            float width = listing.ColumnWidth - ResetButtonSize - 8f;
            Rect row = Row(listing, label, width - 24f, (key + "_Desc").Translate());
            Widgets.CheckboxLabeled(new Rect(row.x, row.y, width, row.height), label, ref value);
            if (ResetButton(row, value != defaultValue, (defaultValue ? "On" : "Off").Translate())) value = defaultValue;
        }

        // 原版滑杆不理会 GUI.enabled，停用时要自己挡掉输入并画淡
        private static void Slider(Listing_Standard listing, string key, ref float value, float defaultValue, float min, float max,
            Func<float, string> format, float step = 0.01f, bool enabled = true)
        {
            string label = key.Translate(format(value));
            float labelWidth = listing.ColumnWidth * 0.5f;
            Rect row = Row(listing, label, labelWidth, (key + "_Desc").Translate());
            using (new TextBlock(TextAnchor.MiddleLeft, enabled ? Color.white : ColoredText.SubtleGrayColor))
            {
                Widgets.Label(new Rect(row.x, row.y, labelWidth, row.height), label);
            }
            Rect bar = new(row.x + labelWidth + 8f, row.y, row.width - labelWidth - ResetButtonSize - 16f, row.height);
            if (!enabled)
            {
                if (Event.current.type != EventType.Repaint) return;
                Widgets.HorizontalSlider(bar, value, min, max, middleAlignment: true);
                Color cover = Widgets.MenuSectionBGFillColor;
                cover.a = 0.7f;
                Widgets.DrawBoxSolid(bar, cover);
                return;
            }
            float moved = Widgets.HorizontalSlider(bar, value, min, max, middleAlignment: true);
            if (!Mathf.Approximately(moved, value)) value = Mathf.Clamp(Mathf.Round(moved / step) * step, min, max);
            if (ResetButton(row, !Near(value, defaultValue), format(defaultValue))) value = defaultValue;
        }

        // 选项的说明直接写在下面，不用一个个停上去看
        private static bool Option(Listing_Standard listing, string key, bool chosen, bool enabled = true)
        {
            string label = key.Translate();
            string desc = (key + "_Desc").Translate();
            float textWidth = listing.ColumnWidth - OptionIndent - 24f - 12f;
            float labelHeight = Text.CalcHeight(label, textWidth);
            Rect row = listing.GetRect(labelHeight + Text.CalcHeight(desc, textWidth) + 6f);
            row.xMin += OptionIndent;
            listing.Gap(2f);
            if (chosen && enabled) Widgets.DrawLightHighlight(row);
            if (enabled) Widgets.DrawHighlightIfMouseover(row);
            Rect text = new(row.x + 24f + 8f, row.y + 3f, textWidth, labelHeight);
            using (new TextBlock(TextAnchor.UpperLeft, enabled ? Color.white : ColoredText.SubtleGrayColor))
            {
                Widgets.Label(text, label);
                GUI.color = ColoredText.SubtleGrayColor;
                Widgets.Label(new Rect(text.x, text.yMax, textWidth, row.yMax - text.yMax), desc);
            }
            Widgets.RadioButton(row.x + 2f, row.y + 3f, chosen, !enabled);
            return enabled && Widgets.ButtonInvisible(row) && !chosen;
        }

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.001f;
        private static string Percent(float v) => v.ToStringPercent();
        private static string Whole(float v) => v.ToString("F0");
        private static string Factor(float v) => v.ToString("0.00");
        private static string Hours(float v) => v.ToString("0.0");

        #endregion

        #region 停机与登机

        private static void DrawDockingTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance, d = defaults;
            Section(listing, "MF_Settings_Section_Docking", true);
            Check(listing, "MF_Settings_AutoUndock", ref s.autoUndockWhenDone, d.autoUndockWhenDone);
            Check(listing, "MF_Settings_AutoDockTreatment", ref s.autoDockForTreatment, d.autoDockForTreatment);
            Section(listing, "MF_Settings_FieldDock_Title");
            Slider(listing, "MF_Settings_FieldSeizeChance", ref s.fieldSeizeChance, d.fieldSeizeChance, 0f, 1f, Percent);
            bool seize = s.fieldSeizeChance > 0f;
            Slider(listing, "MF_Settings_FieldSeizeDistance", ref s.fieldSeizeDistance, d.fieldSeizeDistance, 5f, 60f, Whole, 1f, seize);
            Slider(listing, "MF_Settings_LockHackMultiplier", ref s.lockHackMultiplier, d.lockHackMultiplier, 1f, 15f, Factor, 0.25f, seize);
        }

        private static bool DockingChanged()
        {
            ExosuitSettings s = Instance, d = defaults;
            return s.autoUndockWhenDone != d.autoUndockWhenDone || s.autoDockForTreatment != d.autoDockForTreatment
                || !Near(s.fieldSeizeChance, d.fieldSeizeChance) || !Near(s.fieldSeizeDistance, d.fieldSeizeDistance)
                || !Near(s.lockHackMultiplier, d.lockHackMultiplier);
        }

        private static void ResetDocking()
        {
            ExosuitSettings s = Instance, d = defaults;
            s.autoUndockWhenDone = d.autoUndockWhenDone;
            s.autoDockForTreatment = d.autoDockForTreatment;
            s.fieldSeizeChance = d.fieldSeizeChance;
            s.fieldSeizeDistance = d.fieldSeizeDistance;
            s.lockHackMultiplier = d.lockHackMultiplier;
        }

        #endregion

        #region 战斗平衡

        private static void DrawCombatTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance, d = defaults;
            bool ce = ExosuitArmorModel.CombatExtendedActive;

            // CE 自己算护甲，护甲模式整段不显示；结构值倍率仍然有效
            if (ce)
            {
                Note(listing, "MF_Settings_Combat_CEActive".Translate(), ColorLibrary.RedReadable);
            }
            else
            {
                Note(listing, "MF_Settings_Combat_Intro".Translate(), Color.white);
                Section(listing, "MF_Settings_Section_ArmorMode");
                if (Option(listing, "MF_ArmorMode_Balanced", s.armorMode == ArmorMode.Balanced)) s.armorMode = ArmorMode.Balanced;
                if (Option(listing, "MF_ArmorMode_Original", s.armorMode == ArmorMode.Original)) s.armorMode = ArmorMode.Original;

                bool balanced = s.armorMode == ArmorMode.Balanced;
                Section(listing, "MF_Settings_Section_BalancedValues");
                Slider(listing, "MF_Settings_ArmorEffectiveness", ref s.armorEffectiveness, d.armorEffectiveness, 0.5f, 1f, Percent, enabled: balanced);
                Slider(listing, "MF_Settings_MaxDeflect", ref s.maxDeflectChance, d.maxDeflectChance, 0f, 1f, Percent, enabled: balanced);
                Slider(listing, "MF_Settings_MinWear", ref s.minStructureWear, d.minStructureWear, 0f, 0.3f, Percent, enabled: balanced);
                Slider(listing, "MF_Settings_PilotPenetration", ref s.pilotPenetrationMax, d.pilotPenetrationMax, 0f, 0.6f, Percent, enabled: balanced);
                Slider(listing, "MF_Settings_ImpactTransfer", ref s.impactTransfer, d.impactTransfer, 0f, 0.3f, Percent, enabled: balanced);
            }

            Section(listing, "MF_Settings_Section_Structure");
            Slider(listing, "MF_Settings_StructureMultiplier", ref s.structureMultiplier, d.structureMultiplier, 0.5f, 2f, Factor, 0.05f);

            if (ce) return;
            Section(listing, "MF_Settings_PreviewTitle");
            DrawPreviewTable(listing);
        }

        private static bool CombatChanged()
        {
            ExosuitSettings s = Instance, d = defaults;
            return s.armorMode != d.armorMode || !Near(s.armorEffectiveness, d.armorEffectiveness) || !Near(s.maxDeflectChance, d.maxDeflectChance)
                || !Near(s.minStructureWear, d.minStructureWear) || !Near(s.pilotPenetrationMax, d.pilotPenetrationMax)
                || !Near(s.impactTransfer, d.impactTransfer) || !Near(s.structureMultiplier, d.structureMultiplier);
        }

        private static void ResetCombat()
        {
            ExosuitSettings s = Instance, d = defaults;
            s.armorMode = d.armorMode;
            s.armorEffectiveness = d.armorEffectiveness;
            s.maxDeflectChance = d.maxDeflectChance;
            s.minStructureWear = d.minStructureWear;
            s.pilotPenetrationMax = d.pilotPenetrationMax;
            s.impactTransfer = d.impactTransfer;
            s.structureMultiplier = d.structureMultiplier;
        }

        // 预览表：常见的护甲 / 穿甲组合在两种模式下的无伤、减半、全伤机率和期望结构伤害
        private static readonly (float armor, float pen)[] previewRows =
        [
            (1.0f, 0.15f), (1.0f, 0.35f), (1.6f, 0.15f), (1.6f, 0.35f), (1.6f, 0.6f), (2.2f, 0.15f), (2.2f, 0.35f), (2.2f, 0.6f),
        ];

        private static readonly float[] previewWidths = [0.1f, 0.1f, 0.25f, 0.15f, 0.25f, 0.15f];

        private static void DrawPreviewTable(Listing_Standard listing)
        {
            string odds = "MF_Preview_Odds".Translate(), expected = "MF_Preview_Expected".Translate();
            bool balanced = Instance.armorMode == ArmorMode.Balanced;
            float rowH = Text.LineHeight + 2f;

            // 两层表头：上层是模式，目前使用的模式整栏加亮
            Rect top = listing.GetRect(rowH);
            float half = top.width * 0.4f;
            Rect original = new(top.x + top.width * 0.2f, top.y, half, rowH), balancedRect = new(top.x + top.width * 0.6f, top.y, half, rowH);
            Rect active = balanced ? balancedRect : original;
            active.height = rowH * (previewRows.Length + 2);
            Widgets.DrawHighlightSelected(active);
            using (new TextBlock(TextAnchor.MiddleCenter))
            {
                Widgets.Label(original, "MF_Preview_Original".Translate());
                Widgets.Label(balancedRect, "MF_Preview_Balanced".Translate());
            }
            DrawRow(listing.GetRect(rowH), ["MF_Preview_Armor".Translate(), "MF_Preview_AP".Translate(), odds, expected, odds, expected], ColoredText.SubtleGrayColor);
            for (int i = 0; i < previewRows.Length; i++)
            {
                (float armor, float pen) = previewRows[i];
                ArmorOdds o = ExosuitArmorModel.OriginalOdds(armor, pen);
                ArmorOdds b = ExosuitArmorModel.BalancedOdds(armor, pen);
                Rect row = listing.GetRect(rowH);
                if (i % 2 == 0) Widgets.DrawLightHighlight(row);
                DrawRow(row,
                [
                    armor.ToStringPercent(), pen.ToStringPercent(),
                    o.ToShortString(), o.ExpectedFraction(0f).ToStringPercent(),
                    b.ToShortString(), b.ExpectedFraction(Instance.minStructureWear).ToStringPercent(),
                ], Color.white);
            }
            listing.Gap(6f);
            Note(listing, "MF_Preview_Legend".Translate(), ColoredText.SubtleGrayColor);
        }

        private static void DrawRow(Rect rect, string[] cells, Color color)
        {
            float x = rect.x;
            using (new TextBlock(TextAnchor.MiddleCenter, color))
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    float w = rect.width * previewWidths[i];
                    Widgets.Label(new Rect(x, rect.y, w, rect.height), cells[i]);
                    x += w;
                }
            }
        }

        #endregion

        #region 损毁与卤获

        private static void DrawDamageTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance, d = defaults;
            Section(listing, "MF_Settings_Section_Wreck", true);
            Check(listing, "MF_Settings_EnableWreck", ref s.enableModuleWreck, d.enableModuleWreck);

            // 关掉完全损坏，或核心归零直接击毁时，都不会有瘫痪机体，后面的设定就没有作用
            bool wreck = s.enableModuleWreck;
            Section(listing, "MF_Settings_CoreZero");
            if (Option(listing, "MF_CoreZero_Disable", s.coreZeroBehavior == CoreZeroBehavior.Disable, wreck)) s.coreZeroBehavior = CoreZeroBehavior.Disable;
            if (Option(listing, "MF_CoreZero_Destroy", s.coreZeroBehavior == CoreZeroBehavior.Destroy, wreck)) s.coreZeroBehavior = CoreZeroBehavior.Destroy;
            bool frames = wreck && s.coreZeroBehavior == CoreZeroBehavior.Disable;
            Slider(listing, "MF_Settings_Overkill", ref s.overkillThreshold, d.overkillThreshold, 0.1f, 2f, Percent, 0.05f, frames);

            Section(listing, "MF_Settings_EnemyCapture");
            foreach (EnemyFrameCapture mode in captureModes)
            {
                if (Option(listing, "MF_EnemyCapture_" + mode, s.enemyFrameCapture == mode, frames)) s.enemyFrameCapture = mode;
            }
            Slider(listing, "MF_Settings_SelfDestruct", ref s.captureSelfDestructChance, d.captureSelfDestructChance, 0f, 1f, Percent,
                enabled: frames && s.enemyFrameCapture == EnemyFrameCapture.HackRequired);
        }

        private static readonly EnemyFrameCapture[] captureModes = [EnemyFrameCapture.HackRequired, EnemyFrameCapture.Forbidden, EnemyFrameCapture.Free];

        private static bool DamageChanged()
        {
            ExosuitSettings s = Instance, d = defaults;
            return s.enableModuleWreck != d.enableModuleWreck || s.coreZeroBehavior != d.coreZeroBehavior || s.enemyFrameCapture != d.enemyFrameCapture
                || !Near(s.overkillThreshold, d.overkillThreshold) || !Near(s.captureSelfDestructChance, d.captureSelfDestructChance);
        }

        private static void ResetDamage()
        {
            ExosuitSettings s = Instance, d = defaults;
            s.enableModuleWreck = d.enableModuleWreck;
            s.coreZeroBehavior = d.coreZeroBehavior;
            s.overkillThreshold = d.overkillThreshold;
            s.enemyFrameCapture = d.enemyFrameCapture;
            s.captureSelfDestructChance = d.captureSelfDestructChance;
        }

        #endregion

        #region 无人机

        private static void DrawUnmannedTab(Listing_Standard listing)
        {
            ExosuitSettings s = Instance, d = defaults;
            Note(listing, "MF_Settings_Drone_Intro".Translate(), Color.white);
            Section(listing, "MF_Settings_Section_DroneReturn");
            Slider(listing, "MF_Settings_DroneReturnStructure", ref s.droneReturnStructure, d.droneReturnStructure, 0f, 0.95f, Percent);
            Slider(listing, "MF_Settings_DroneReturnFuel", ref s.droneReturnFuel, d.droneReturnFuel, 0f, 0.95f, Percent);
            Check(listing, "MF_Settings_DroneReturnAmmo", ref s.droneReturnOutOfAmmo, d.droneReturnOutOfAmmo);
            Section(listing, "MF_Settings_Section_DroneDuty");
            Slider(listing, "MF_Settings_DroneGuardRadius", ref s.droneGuardRadius, d.droneGuardRadius, 5f, 55f, Whole, 1f);
            float hours = s.droneAlertStandDownTicks / 2500f;
            Slider(listing, "MF_Settings_DroneStandDown", ref hours, d.droneAlertStandDownTicks / 2500f, 0.2f, 12f, Hours, 0.1f);
            s.droneAlertStandDownTicks = Mathf.RoundToInt(hours * 10f) * 250;
        }

        private static bool UnmannedChanged()
        {
            ExosuitSettings s = Instance, d = defaults;
            return !Near(s.droneReturnStructure, d.droneReturnStructure) || !Near(s.droneReturnFuel, d.droneReturnFuel)
                || s.droneReturnOutOfAmmo != d.droneReturnOutOfAmmo || s.droneAlertStandDownTicks != d.droneAlertStandDownTicks
                || !Near(s.droneGuardRadius, d.droneGuardRadius);
        }

        private static void ResetUnmanned()
        {
            ExosuitSettings s = Instance, d = defaults;
            s.droneReturnStructure = d.droneReturnStructure;
            s.droneReturnFuel = d.droneReturnFuel;
            s.droneReturnOutOfAmmo = d.droneReturnOutOfAmmo;
            s.droneAlertStandDownTicks = d.droneAlertStandDownTicks;
            s.droneGuardRadius = d.droneGuardRadius;
        }

        #endregion

        #endregion
    }
}
