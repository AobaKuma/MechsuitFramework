using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 一次命中在护甲判定后的三种结果机率
    public struct ArmorOdds
    {
        public float none;
        public float half;
        public float full;

        public ArmorOdds(float none, float half)
        {
            this.none = none;
            this.half = half;
            full = Mathf.Max(0f, 1f - none - half);
        }

        public static ArmorOdds Mix(float weightA, ArmorOdds a, ArmorOdds b)
        {
            float wb = 1f - weightA;
            return new ArmorOdds(a.none * weightA + b.none * wb, a.half * weightA + b.half * wb);
        }

        // 期望结构伤害（占原始伤害的比例）；minWear 是每次命中至少扣的比例
        public readonly float ExpectedFraction(float minWear)
        {
            return none * minWear + half * Mathf.Max(0.5f, minWear) + full;
        }

        public readonly string ToShortString()
        {
            return $"{none.ToStringPercent()} / {half.ToStringPercent()} / {full.ToStringPercent()}";
        }
    }

    // 机体结构值的护甲计算（§8）。原始模式 = 框架原本的规则；均衡模式让机体在战斗中会实际掉结构值。
    // CE 启用时一律走原始模式，均衡模式只作用于原版战斗。
    public static class ExosuitArmorModel
    {
        private static bool? ceActive;
        public static bool CombatExtendedActive => ceActive ??= ModLister.GetActiveModWithIdentifier("ceteam.combatextended", true) != null;

        public static bool BalancedActive => ExosuitSettings.Instance.armorMode == ArmorMode.Balanced && !CombatExtendedActive;

        // 冲击传导的伤害正在打向驾驶员：机体不再吸收这一笔
        [ThreadStatic]
        public static bool passingThroughToPilot;

        // 上一次 ApplyBalanced 是否完全偏转（用于特效）
        [ThreadStatic]
        public static bool lastDeflected;

        #region 机率

        // 原版 ArmorUtility.ApplyArmor：m = max(护甲 − 穿甲, 0)，P(无伤) = m/2，P(减半) 到 m 为止
        public static ArmorOdds VanillaOdds(float armor, float pen)
        {
            float m = Mathf.Max(armor - pen, 0f);
            float none = Mathf.Min(m * 0.5f, 1f);
            float half = Mathf.Min(m, 1f) - none;
            return new ArmorOdds(none, half);
        }

        // 框架原始：穿甲 ×2 > 护甲时，有 25% 机率护甲减半
        public static ArmorOdds OriginalOdds(float armor, float pen)
        {
            ArmorOdds normal = VanillaOdds(armor, pen);
            if (pen * 2f > armor)
            {
                return ArmorOdds.Mix(0.25f, VanillaOdds(armor / 2f, pen), normal);
            }
            return normal;
        }

        // 均衡：护甲先乘有效系数，完全偏转的机率有上限
        public static ArmorOdds BalancedOdds(float armor, float pen)
        {
            ExosuitSettings s = ExosuitSettings.Instance;
            float m = Mathf.Max(armor * s.armorEffectiveness - pen, 0f);
            float none = Mathf.Min(m * 0.5f, s.maxDeflectChance);
            float half = Mathf.Max(0f, Mathf.Min(m, 1f) - none);
            return new ArmorOdds(none, half);
        }

        #endregion

        #region 实际计算

        public static float ApplyBalanced(float amount, float armor, float pen)
        {
            ArmorOdds odds = BalancedOdds(armor, pen);
            float roll = Rand.Value;
            float result;
            lastDeflected = false;
            if (roll < odds.none)
            {
                result = 0f;
                lastDeflected = true;
            }
            else if (roll < odds.none + odds.half)
            {
                result = GenMath.RoundRandom(amount / 2f);
            }
            else
            {
                result = amount;
            }
            return Mathf.Max(result, amount * ExosuitSettings.Instance.minStructureWear);
        }

        // 这一击是否穿过机体直接打到驾驶员
        public static bool RollPilotHit(Exosuit_Core core)
        {
            float hp = core.HPPercent;
            if (!BalancedActive)
            {
                return hp < core.ArmorBreakdownThreshold && Rand.Chance(0.25f);
            }
            // 结构值越低越容易打穿：满血 0%，归零时达到上限；开放式机体（门槛较高）保留原本的保底机率
            float chance = ExosuitSettings.Instance.pilotPenetrationMax * (1f - hp);
            if (hp < core.ArmorBreakdownThreshold) chance = Mathf.Max(chance, 0.25f);
            return Rand.Chance(chance);
        }

        // 钝击、爆炸被机体吸收后，有一部分以钝击传给驾驶员
        public static void TryTransferImpact(Exosuit_Core core, DamageInfo dinfo, float rawAmount)
        {
            if (!BalancedActive) return;
            float factor = ExosuitSettings.Instance.impactTransfer;
            if (factor <= 0f) return;
            if (dinfo.Def != DamageDefOf.Blunt && !dinfo.Def.isExplosive) return;
            Pawn pilot = core.Wearer;
            if (pilot == null || pilot.Dead || !pilot.Spawned || core.Destroyed || !pilot.apparel.Contains(core)) return;
            if (Building_MaintenanceBay.PawnInBuilding(pilot)) return;
            int amount = GenMath.RoundRandom(rawAmount * factor);
            if (amount <= 0) return;

            passingThroughToPilot = true;
            try
            {
                pilot.TakeDamage(new DamageInfo(DamageDefOf.Blunt, amount, 0f, -1f, dinfo.Instigator));
            }
            finally
            {
                passingThroughToPilot = false;
            }
        }

        #endregion
    }
}
