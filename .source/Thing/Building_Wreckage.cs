using RimWorld;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace Exosuit
{
    public class Building_Wreckage : Building_Casket
    {
        public void SetContained(Thing thing)
        {
            innerContainer.TryAdd(thing);
        }
        // 靠机体行动的驾驶员离开残骸后才判定倒地（在残骸里没有生成在地图上）
        private List<Pawn> PilotsInside() => [.. innerContainer.OfType<Pawn>()];

        public override void EjectContents()
        {
            List<Pawn> pilots = PilotsInside();
            base.EjectContents();
            pilots.ForEach(MobilityAssistUtility.RefreshPilot);
        }

        public override void Destroy(DestroyMode mode)
        {
            List<Pawn> pilots = PilotsInside();
            if (mode == DestroyMode.Deconstruct)
            {
                for (int i = moduleContainer.Count - 1; i >= 0; --i)
                {
                    if (Rand.Bool)
                    {
                        Thing slug = ThingMaker.MakeThing(RimWorld.ThingDefOf.ChunkSlagSteel);
                        GenDrop.TryDropSpawn(slug, Position, Map, ThingPlaceMode.Near, out var _);
                    }
                    // 只有模块会受损；用模块自己的耐久上限（原本误用残骸的上限）
                    Thing t = moduleContainer[i];
                    if (t.def.useHitPoints && t.IsModule())
                    {
                        t.HitPoints = Mathf.Max(1, (int)(t.MaxHitPoints * Rand.Range(0.15f, 0.5f)));
                    }
                    GenDrop.TryDropSpawn(moduleContainer[i], Position, Map, ThingPlaceMode.Near, out var _);
                }
            }
            else if (mode ==DestroyMode.KillFinalize)
            {
                for (int i = moduleContainer.Count - 1; i >= 0; i--)
                {
                    Thing slug = ThingMaker.MakeThing(RimWorld.ThingDefOf.ChunkSlagSteel);
                    GenDrop.TryDropSpawn(slug, Position, Map, ThingPlaceMode.Direct, out var _);
                }
            }
            base.Destroy(mode);
            pilots.ForEach(MobilityAssistUtility.RefreshPilot);
        }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref moduleContainer, "moduleContainer", LookMode.Deep);
            if (Scribe.mode==LoadSaveMode.PostLoadInit && moduleContainer == null)
            {
                moduleContainer = [];
            }
        }

        public List<Thing> moduleContainer = [];
    }
}