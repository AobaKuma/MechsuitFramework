// 当白昼倾坠之时
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 收容瘫痪机体与敌方机体的破解（§7.4、§7.5）
    public partial class Building_MaintenanceBay
    {
        private bool hackLocked;
        private Faction hackLockedFaction;
        private float hackWorkDone;

        // 「需破解」：破解完成前模块不能装也不能拆，也不能登机或对接。改成「直接可用」时立即解除。
        public bool HackLocked => hackLocked && ExosuitSettings.Instance.enemyFrameCapture != EnemyFrameCapture.Free;

        public bool CoreWrecked => Core != null && Core.IsWreckedModule();

        // 工作量依内含模块的总市值计算
        public float HackWorkTotal
        {
            get
            {
                float value = DummyModules.Sum(m => m?.MarketValue ?? 0f);
                return Mathf.Clamp(value * 2f, 2000f, 30000f);
            }
        }

        public float HackProgress => Mathf.Clamp01(hackWorkDone / HackWorkTotal);

        #region 收容

        public AcceptanceReport CanReceiveFrame(DisabledFrame frame)
        {
            if (!Spawned || !Ext.AcceptsDisabledFrame) return false;
            if (Faction != Faction.OfPlayer) return false;
            if (frame != null && frame.IsForeign && ExosuitSettings.Instance.enemyFrameCapture == EnemyFrameCapture.Forbidden)
            {
                return "MF_Frame_CaptureForbidden".Translate();
            }
            if (IsOccupied || !DummyModules.NullOrEmpty() || hackLocked || pendingModuleWork.Count > 0)
            {
                return "WG_BayOccupied".Translate();
            }
            return true;
        }

        // 送达：模块放上假人；外来机体在「需破解」模式下锁住
        public void AcceptDisabledFrame(DisabledFrame frame)
        {
            if (frame == null) return;
            foreach (Apparel a in frame.Modules.ToList())
            {
                TryPutOnDummy(a);
            }
            if (frame.IsForeign && ExosuitSettings.Instance.enemyFrameCapture == EnemyFrameCapture.HackRequired)
            {
                hackLocked = true;
                hackLockedFaction = frame.originFaction;
                hackWorkDone = 0f;
            }
            if (!frame.Destroyed) frame.Destroy(DestroyMode.Vanish);
            TryUpdateCache(true);
            Messages.Message((HackLocked ? "MF_FrameDelivered_Locked" : "MF_FrameDelivered").Translate(Label), this, MessageTypeDefOf.NeutralEvent);
        }

        #endregion

        #region 破解

        public void AddHackWork(float amount, Pawn worker)
        {
            if (!HackLocked) return;
            hackWorkDone += amount;
            if (hackWorkDone >= HackWorkTotal)
            {
                CompleteHack(worker);
            }
        }

        // 完成：每个未损坏的模块各自擲一次自毁（§7.5）
        public void CompleteHack(Pawn worker)
        {
            hackLocked = false;
            hackLockedFaction = null;
            hackWorkDone = 0f;
            float chance = ExosuitSettings.Instance.captureSelfDestructChance;
            int destroyed = 0;
            foreach (Apparel a in DummyModules)
            {
                if (a == null || !a.IsModule(out CompSuitModule comp) || comp.Wrecked) continue;
                if (Rand.Chance(chance))
                {
                    comp.SetWrecked(true);
                    destroyed++;
                }
            }
            TryUpdateCache(true);
            Messages.Message("MF_HackComplete".Translate(Label, destroyed), this,
                destroyed > 0 ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.PositiveEvent);
        }

        // 放弃：把整台机体还原成瘫痪机体放在旁边，之后只能原地拆解
        public void AbandonCapturedFrame()
        {
            List<Apparel> modules = DummyModules.Where(a => a != null).ToList();
            Faction origin = hackLockedFaction;
            hackLocked = false;
            hackLockedFaction = null;
            hackWorkDone = 0f;
            if (modules.Count > 0 && Spawned)
            {
                DisabledFrame frame = DisabledFrame.Make(origin);
                foreach (Apparel a in modules) frame.AddModule(a);
                GenPlace.TryPlaceThing(frame, InteractionCell, Map, ThingPlaceMode.Near);
            }
            pendingModuleWork.Clear();
            TryUpdateCache(true);
        }

        #endregion

        private IEnumerable<Gizmo> GetCaptureGizmos()
        {
            if (!Faction.IsPlayer) yield break;
            if (HackLocked)
            {
                yield return new Command_Action
                {
                    defaultLabel = "MF_AbandonCapture".Translate(),
                    defaultDesc = "MF_AbandonCapture_Desc".Translate(),
                    icon = TexCommand.ForbidOn,
                    action = () => Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "MF_AbandonCapture_Confirm".Translate(), SyncAbandon, destructive: true)),
                };
                yield break;
            }
            if (CoreWrecked && CoreSlot != null)
            {
                Command_Action dismantle = new()
                {
                    defaultLabel = "MF_DismantleAll".Translate(),
                    defaultDesc = "MF_DismantleAll_Desc".Translate(),
                    icon = TexCommand.ClearPrioritizedWork,
                    action = SyncDismantleAll,
                };
                if (pendingModuleWork.Count > 0) dismantle.Disable("MF_DismantleAll_Pending".Translate());
                yield return dismantle;
            }
        }

        [Multiplayer.API.SyncMethod]
        private void SyncAbandon() => AbandonCapturedFrame();

        // 全部拆除 = 拆掉核心槽（会先排入其他模块的拆除）
        [Multiplayer.API.SyncMethod]
        private void SyncDismantleAll() => RequestRemoveModule(CoreSlot);

        private SlotDef CoreSlot => occupiedSlots.Keys.FirstOrDefault(s => s != null && s.isCoreFrame);

        private void AppendCaptureInspect(StringBuilder sb)
        {
            void Line(string text)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(text);
            }
            if (HackLocked)
            {
                Line("MF_Bay_HackLocked_Inspect".Translate(hackLockedFaction?.Name ?? "MF_DisabledFrame_NoFaction".Translate().ToString(), HackProgress.ToStringPercent()));
            }
            else if (CoreWrecked)
            {
                Line("MF_Bay_CoreWrecked".Translate());
            }
        }

        private void ExposeCapture()
        {
            Scribe_Values.Look(ref hackLocked, "hackLocked", false);
            Scribe_References.Look(ref hackLockedFaction, "hackLockedFaction");
            Scribe_Values.Look(ref hackWorkDone, "hackWorkDone", 0f);
        }
    }
}
