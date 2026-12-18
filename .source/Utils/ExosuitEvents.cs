using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 上下机的情境（§2.8）
    public enum GearContext
    {
        Gantry,
        Field,
        Assisted,
        DockedCoreSwap,
        ToDrone,
        ForcedSeparation,
        Ejected,
    }

    // 驾驶员与机体分开的原因（§2.7）
    public enum EjectReason
    {
        CoreDisabled,
        ForcedSeparation,
        Destroyed,
        AITakeover,
    }

    // 登机时间的情境（§2.6）
    public enum BoardingContext
    {
        Gantry,
        Field,
        Assisted,
        Hack,
        BoardDrone,
    }

    // 模块上的组件实现这个接口，就会在所属机体上下机时被通知（比照 IExosuitDestructionHandler）
    public interface IExosuitGearHandler
    {
        void Notify_PilotGearedUp(Pawn pilot, Exosuit_Core core, GearContext context);
        void Notify_PilotGearedDown(Pawn pilot, Exosuit_Core core, GearContext context);
    }

    // 给外部模组监听的通用事件。能力 worker 的钩子只对挂了该能力的机体有效，这里对所有机体有效。
    public static class ExosuitEvents
    {
        public static event Action<Pawn, Exosuit_Core, GearContext> OnGearedUp;
        public static event Action<Pawn, Exosuit_Core, GearContext> OnGearedDown;
        public static event Action<Pawn, EjectReason> OnPilotEjected;
        public static event Action<Exosuit_Core> OnFrameDisabled;
        public static event Action<Thing, Exosuit_Core> OnModuleWrecked;

        // 上机完成后调用：modules 是刚穿上的全部模块
        public static void NotifyGearedUp(Pawn pilot, Exosuit_Core core, GearContext context)
        {
            if (pilot == null || core == null) return;
            CapabilitySet set = core.Capabilities;
            foreach (CapabilityWorker w in set.Workers)
            {
                Try(() => w.Notify_GearedUp(pilot, core, set), w.def);
            }
            foreach (Apparel a in ModulesOf(core))
            {
                foreach (ThingComp c in a.AllComps)
                {
                    if (c is IExosuitGearHandler h) Try(() => h.Notify_PilotGearedUp(pilot, core, context), a);
                }
            }
            if (core.Extesnsion?.thoughtOnGearUp is ThoughtDef thought)
            {
                pilot.needs?.mood?.thoughts?.memories?.TryGainMemory(thought);
            }
            Try(() => OnGearedUp?.Invoke(pilot, core, context), null);
        }

        // 下机完成后调用：core 和 modules 已经离开驾驶员，set 是下机前的能力
        public static void NotifyGearedDown(Pawn pilot, Exosuit_Core core, IEnumerable<Apparel> modules, CapabilitySet set, GearContext context)
        {
            if (pilot == null) return;
            if (set != null)
            {
                foreach (CapabilityWorker w in set.Workers)
                {
                    Try(() => w.Notify_GearedDown(pilot, set), w.def);
                }
            }
            if (modules != null)
            {
                foreach (Apparel a in modules)
                {
                    if (a == null || a.Destroyed) continue;
                    foreach (ThingComp c in a.AllComps)
                    {
                        if (c is IExosuitGearHandler h) Try(() => h.Notify_PilotGearedDown(pilot, core, context), a);
                    }
                }
            }
            if (core?.Extesnsion?.thoughtOnGearDown is ThoughtDef thought)
            {
                pilot.needs?.mood?.thoughts?.memories?.TryGainMemory(thought);
            }
            Try(() => OnGearedDown?.Invoke(pilot, core, context), null);
        }

        public static void NotifyPilotEjected(Pawn pilot, EjectReason reason)
        {
            Try(() => OnPilotEjected?.Invoke(pilot, reason), null);
        }

        public static void NotifyFrameDisabled(Exosuit_Core core)
        {
            Try(() => OnFrameDisabled?.Invoke(core), null);
        }

        public static void NotifyModuleWrecked(Thing module, Exosuit_Core core)
        {
            Try(() => OnModuleWrecked?.Invoke(module, core), null);
        }

        private static IEnumerable<Apparel> ModulesOf(Exosuit_Core core)
        {
            foreach (Thing t in core.modules)
            {
                if (t is Apparel a) yield return a;
            }
        }

        // 监听者出错不能中断上下机流程
        private static void Try(Action action, object source)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Error($"[Exosuit] Gear event handler {source?.ToString() ?? "listener"} threw: {e}");
            }
        }
    }
}
