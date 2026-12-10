
using RimWorld;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace Exosuit
{
    public class StatPart_CarryingCapacity : StatPart
    {
        private static readonly Dictionary<Thing, float> TakenMass = [];
        private static readonly Dictionary<Thing, float> AddonMass = [];
        // CE 的負重屬性叫 CarryWeight；裝備本身的 CarryWeight offset 已經由
        // StatWorker 加進 pawn 的數值，所以這裡只能補「CarryWeight 還沒涵蓋」的差額。
        // DMS MobileDragoon 的 frame 同時寫了 CarryWeight 與 CarryingCapacity，
        // 若直接加 core.Capacity 會變成兩倍。
        private bool IsCEStat => parentStat != null && parentStat.defName == "CarryWeight";

        private float GetCEAddition(Apparel item)
        {
            // 用 StatOffsetFromGear 取得「實際會被加到 pawn 身上」的數值，
            // 這樣模組品質等 StatPart 的影響也一併算進去，避免重複或漏算。
            float cap = StatWorker.StatOffsetFromGear(item, StatDefOf.CarryingCapacity);
            if (cap == 0f) return 0f;
            float native = parentStat != null ? StatWorker.StatOffsetFromGear(item, parentStat) : 0f;
            return native < cap ? cap - native : 0f;
        }

        private float GetCEAddition(Exosuit_Core core)
        {
            float sum = 0f;
            foreach (Apparel item in core.modules.Cast<Apparel>())
            {
                sum += GetCEAddition(item);
            }
            return sum;
        }

        public override string ExplanationPart(StatRequest req)
        {
            if (!IsWorking(req, out Exosuit_Core core))
            {
                return null;
            }

            bool ceStat = IsCEStat;
            TakenMass.Clear();
            AddonMass.Clear();
            foreach (Apparel item in core.modules.Cast<Apparel>())
            {
                //額外攜帶量
                float v = ceStat
                    ? GetCEAddition(item)
                    : item.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.CarryingCapacity);
                if (v != 0)
                {
                    AddonMass.Add(item, v);
                }

                Thing module = item.GetComp<CompSuitModule>().PeakConverted();
                //質量(會在佔用質量的同時增加同等攜帶量)
                v = module != null ? module.GetStatValue(StatDefOf.Mass) : 0;
                if (v != 0)
                {
                    TakenMass.Add(item, v);
                }
            }
            string line = "\n\n" + "WG_PilotingFrame".Translate();

            line += "\n\n" + "WG_ArmorDeadWeight".Translate() + " " + core.DeadWeight.ToStringMass();
            if (TakenMass.NullOrEmpty()) return line;
            foreach (var pair in TakenMass)
            {
                line += "\n    " + pair.Key.LabelShort + ": " + pair.Value.ToStringMass();
            }

            line += "\n\n" + "WG_ArmorCapacity".Translate() + " {0}".Formatted((ceStat ? GetCEAddition(core) : core.Capacity).ToStringMass());
            if (AddonMass.NullOrEmpty()) return line;
            foreach (var p in AddonMass)
            {
                line += "\n    " + p.Key.LabelShort + ": +" + p.Value.ToStringMass();
            }
            return line;
        }

        public override void TransformValue(StatRequest req, ref float val)
        {
            if (IsWorking(req, out Exosuit_Core core))
            {
                val += IsCEStat ? GetCEAddition(core) : core.Capacity;
            }
        }
        private bool IsWorking(StatRequest req, out Exosuit_Core core)
        {
            core = null;
            if (req.HasThing && req.Thing is Pawn pawn)
            {
                return pawn.TryGetExosuitCore(out core);
            }
            return false;
        }
    }
}