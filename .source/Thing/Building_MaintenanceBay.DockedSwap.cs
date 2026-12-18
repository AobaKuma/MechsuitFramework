using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 对接时更换非核心模块（§2.2.1）。工作伫列沿用 ModuleWorkRequest，
    // 这里提供「整备对象的槽位」，并把装卸的最后一步改成作用在驾驶员身上。
    public partial class Building_MaintenanceBay
    {
        // 伫列里的工作属于哪位对接中的驾驶员；null 表示架上的机体
        private Pawn pendingWorkPilot;
        // 卸下的模块武器原本拿在手上：装上新的模块武器后直接换上
        private bool reequipModuleWeapon;

        private readonly Dictionary<SlotDef, Thing> dockedSlots = [];
        private readonly Dictionary<int, SlotDef> dockedPositions = new(7);
        private Pawn dockedSlotsPilot;
        private int dockedSlotsTick = -1;

        public bool SubjectHasCore => SubjectCore != null;

        // 整备对象的槽位：对接时是驾驶员身上的模块，否则是架上的机体
        public Dictionary<SlotDef, Thing> SubjectSlots
        {
            get
            {
                Pawn pilot = DockedPilot;
                if (pilot == null) return occupiedSlots;
                RefreshDockedSlots(pilot);
                return dockedSlots;
            }
        }

        public Dictionary<int, SlotDef> SubjectPositionWSlot
        {
            get
            {
                Pawn pilot = DockedPilot;
                if (pilot == null) return positionWSlot;
                RefreshDockedSlots(pilot);
                return dockedPositions;
            }
        }

        private void RefreshDockedSlots(Pawn pilot)
        {
            int tick = Find.TickManager.TicksGame;
            if (dockedSlotsPilot == pilot && dockedSlotsTick == tick) return;
            dockedSlotsPilot = pilot;
            dockedSlotsTick = tick;
            dockedSlots.Clear();
            dockedPositions.Clear();
            foreach (Apparel a in pilot.apparel.WornApparel)
            {
                if (!a.IsModule(out CompSuitModule comp) || comp.Props.occupiedSlots == null) continue;
                foreach (SlotDef s in comp.Props.occupiedSlots)
                {
                    dockedSlots[s] = a;
                    dockedPositions[s.uiPriority] = s;
                }
            }
        }

        // 物品形态的模块能不能直接装到对接中的驾驶员身上
        public AcceptanceReport CanInstallOnPilot(Pawn pilot, Thing module)
        {
            if (pilot?.apparel == null || module == null || !module.IsModule(out CompSuitModule comp)) return false;
            if (!Ext.CanSwapModulesDocked) return "MF_DockedSwap_NotSupported".Translate();
            if (comp.IsCoreFrame) return "MF_DockedSwap_CoreLocked".Translate();
            if (comp.Wrecked) return false;
            ThingDef worn = comp.Props.EquipedThingDef;
            if (worn?.apparel == null) return false;

            List<SlotDef> disabled = SubjectCore?.GetComp<CompSuitModule>()?.Props.disabledSlots;
            if (disabled != null && comp.Props.occupiedSlots.Any(disabled.Contains)) return "Disabled".Translate();

            bool biocodeBlocked = CompBiocodable.IsBiocoded(module) && !CompBiocodable.IsBiocodedFor(module, pilot);
            if (biocodeBlocked || !MobilityAssistUtility.HasPartsToWear(pilot, worn, pilot.HasCapability(CapabilityDefOf.MF_Cap_MobilityAssist)) || !worn.apparel.PawnCanWear(pilot, ignoreGender: true))
            {
                return "WG_CannotWearModule".Translate(pilot.LabelShort, module.LabelNoParenthesisCap);
            }
            foreach (Apparel a in pilot.apparel.WornApparel)
            {
                if (!pilot.apparel.IsLocked(a) || ApparelUtility.CanWearTogether(a.def, worn, pilot.RaceProps.body)) continue;
                // 同槽位的旧模块会先卸下，不算冲突
                if (a.IsModule(out CompSuitModule old) && old.Props.occupiedSlots.Any(comp.Props.occupiedSlots.Contains)) continue;
                return "WG_CannotWearModule".Translate(pilot.LabelShort, module.LabelNoParenthesisCap);
            }
            return true;
        }

        // 装到驾驶员身上。条件在等待期间改变时保留物品、取消请求
        private void InstallOnPilot(Pawn pilot, Thing module)
        {
            AcceptanceReport report = CanInstallOnPilot(pilot, module);
            if (!report)
            {
                if (!report.Reason.NullOrEmpty()) Messages.Message(report.Reason, pilot, MessageTypeDefOf.RejectInput, false);
                return;
            }
            Thing converted = MechUtility.Conversion(module);
            if (converted is not Apparel a)
            {
                if (converted != null) DropModule(converted);
                return;
            }
            foreach (SlotDef s in a.GetComp<CompSuitModule>().Slots)
            {
                RemoveModulesFromPilot(pilot, s);
            }
            MobilityAssistUtility.WearModule(pilot, a, pilot.HasCapability(CapabilityDefOf.MF_Cap_MobilityAssist));
            if (a.Wearer != pilot)
            {
                Log.Warning($"[Exosuit] {pilot} could not wear {a} while docked at {this}; returning it to storage.");
                foreach (Thing output in MechUtility.ConvertOrSalvage(a)) StoreOrDropNearby(output);
            }
            RecacheDockedPilot(pilot);

            if (a.Wearer == pilot && a.TryGetComp(out CompModuleWeapon weapon) && (reequipModuleWeapon || preferModuleWeapon))
            {
                MechUtility.EquipModuleWeapon(pilot, weapon);
                reequipModuleWeapon = false;
            }
        }

        private void RemoveModulesFromPilot(Pawn pilot, SlotDef slot)
        {
            Dictionary<SlotDef, Thing> slots = SubjectSlots;
            if (slot == null || slot.isCoreFrame || !slots.ContainsKey(slot)) return;
            toRemove.Clear();
            GetSupportedSlotRecur(slot);
            List<Apparel> modules = toRemove.Select(s => slots.TryGetValue(s) as Apparel)
                .Where(a => a != null && a is not Exosuit_Core).Distinct().ToList();
            foreach (Apparel a in modules)
            {
                if (MechUtility.RemoveModuleFromPilot(pilot, a)) reequipModuleWeapon = true;
                foreach (Thing output in MechUtility.ConvertOrSalvage(a)) StoreOrDropNearby(output);
            }
            RecacheDockedPilot(pilot);
        }

        // 每完成一笔就重算结构值、载重与能力
        private void RecacheDockedPilot(Pawn pilot)
        {
            dockedSlotsTick = -1;
            if (pilot.TryGetExosuitCore(out Exosuit_Core core)) core.ModuleRecache();
            pilot.health.capacities.Notify_CapacityLevelsDirty();
            pilot.Drawer?.renderer?.SetAllGraphicsDirty();
        }

        // 驾驶员离开对接：取消所有针对他的工作。模块在完成前一直留在储物架上，不需要搬回
        private void CancelDockedWork(Pawn notify)
        {
            if (pendingWorkPilot == null) return;
            if (pendingModuleWork.Count > 0)
            {
                pendingModuleWork.Clear();
                if (notify != null)
                {
                    Messages.Message("MF_DockedSwap_Cancelled".Translate(notify.LabelShort, Label), this, MessageTypeDefOf.NeutralEvent, false);
                }
            }
            pendingWorkPilot = null;
            reequipModuleWeapon = false;
            dockedSlotsTick = -1;
        }

        // 这个模块是否还有安装请求（安装工作进行中被取消时用）
        public bool HasInstallRequestFor(Thing module)
        {
            CleanupInvalidPendingWork();
            if (module == null) return false;
            return pendingModuleWork.Any(w => w.moduleToInstall == module || (w.moduleDefToReinstall != null && w.moduleDefToReinstall == module.def));
        }

        private void ExposeDockedSwap()
        {
            Scribe_References.Look(ref pendingWorkPilot, "pendingWorkPilot");
            Scribe_Values.Look(ref reequipModuleWeapon, "reequipModuleWeapon", false);
        }
    }
}
