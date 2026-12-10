using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 龙门架假人的生成与校验
    // 假人只是模块的临时穿戴者和渲染载体，不进存档；
    // 其他模组改动 Dummy 种族（改 Human 继承、同名 def 覆盖、改成非人形等）时退回原版 Human，保证模块始终有地方放。
    public static class GantryDummyUtility
    {
        // 退回 Human 生成的假人，渲染时需要额外隐藏身体与头部
        private static readonly HashSet<Pawn> fallbackDummies = [];

        static GantryDummyUtility()
        {
            GameComp_Tool.RegisterStaticCacheCleaner(fallbackDummies.Clear);
        }

        public static bool IsFallbackDummy(Pawn pawn) => fallbackDummies.Count > 0 && fallbackDummies.Contains(pawn);

        public static Pawn MakeDummy()
        {
            Pawn pawn = TryMake(ThingDefOf.Dummy, out string reason);
            if (pawn == null)
            {
                Log.ErrorOnce($"[Exosuit] Gantry dummy race '{ThingDefOf.Dummy?.defName ?? "null"}' is unusable ({reason}). " +
                    "Another mod has probably changed or replaced it. Falling back to Human: modules stay safe, but parked suits may render slightly differently.",
                    0x4D464459);
                pawn = TryMake(RimWorld.ThingDefOf.Human, out reason)
                    ?? throw new InvalidOperationException($"[Exosuit] Cannot create gantry dummy from Human either ({reason}).");
                fallbackDummies.Add(pawn);
            }
            Setup(pawn);
            return pawn;
        }

        private static Pawn TryMake(ThingDef def, out string reason)
        {
            reason = null;
            if (def == null)
            {
                reason = "def missing";
                return null;
            }
            if (def.race == null || def.thingClass == null || !typeof(Pawn).IsAssignableFrom(def.thingClass))
            {
                reason = $"{def.defName} is not a pawn";
                return null;
            }
            if (!def.race.Humanlike || !def.race.ToolUser)
            {
                reason = $"{def.defName} is not a humanlike tool user";
                return null;
            }

            Pawn pawn;
            try
            {
                pawn = ThingMaker.MakeThing(def) as Pawn;
                if (pawn == null)
                {
                    reason = $"{def.defName} did not produce a Pawn";
                    return null;
                }
                // 先给 kindDef，避免组件初始化读到 null
                pawn.kindDef = PawnKindDefOf.Colonist;
                PawnComponentsUtility.CreateInitialComponents(pawn);
            }
            catch (Exception e)
            {
                reason = $"{def.defName} threw while creating: {e.Message}";
                return null;
            }

            if (pawn.apparel == null || pawn.story == null || pawn.ageTracker == null)
            {
                reason = $"{def.defName} has no apparel/story/age tracker";
                return null;
            }
            return pawn;
        }

        // 只做不依赖存档状态的设置，读档 LoadingVars 阶段也能安全调用
        private static void Setup(Pawn pawn)
        {
            pawn.Name = new NameSingle(" ", false);
            pawn.gender = Gender.None;
            pawn.story.bodyType = BodyTypeDefOf.Male;
            pawn.story.headType = HeadTypeDefOf.Stump;
            pawn.story.hairDef = HairDefOf.Bald;
            if (pawn.style != null) pawn.style.beardDef = BeardDefOf.NoBeard;
            LockAdultLifeStage(pawn);
            pawn.genes?.SetXenotypeDirect(XenotypeDefOf.Baseliner);
            pawn.apparel.DestroyAll();
            // 直接写字段：Drafted 的 setter 会碰工作、集群和计时器，读档中途不安全
            pawn.drafter = new Pawn_DraftController(pawn) { draftedInt = true };
            TryAssignIdeo(pawn);
        }

        // 锁定在成年阶段，否则 PawnCanWear 的发育阶段检查会挡住模块
        private static void LockAdultLifeStage(Pawn pawn)
        {
            var stages = pawn.def.race.lifeStageAges;
            if (stages.NullOrEmpty()) return;
            int index = stages.Count - 1;
            for (int i = stages.Count - 1; i >= 0; i--)
            {
                if (stages[i].def != null && stages[i].def.developmentalStage.Has(DevelopmentalStage.Adult))
                {
                    index = i;
                    break;
                }
            }
            pawn.ageTracker.LockCurrentLifeStageIndex(index);
        }

        // 读档时玩家派系可能还没就绪，拿不到就跳过，等读档完成后再调用一次
        public static void TryAssignIdeo(Pawn pawn)
        {
            if (pawn?.ideo == null || pawn.Ideo != null) return;
            if (Current.Game?.World == null) return;
            Ideo ideo = Faction.OfPlayerSilentFail?.ideos?.PrimaryIdeo;
            if (ideo != null) pawn.ideo.SetIdeo(ideo);
        }
    }
}
