// 当白昼倾坠之时
using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    public class ExosuitExt : DefModExtension
    {
        public float BodySizeCap = 1.25f;
        public string RequiredApparelTag = null;
        public HediffDef RequiredHediff = null;
        public bool RequireAdult = true;
        public bool CanGearOff = true;//false for things like 40k dreadnought. 等同挂上 MF_Cap_PermanentLink
        public float minArmorBreakdownThreshold = 0.25f;
        public ThingDef wreckageOverride = null; // 不要在这里使用 ThingDefOf，会导致初始化顺序警告
        public Vector3 bayRenderOffset = Vector3.zero;
        public float bayRenderScale = 1f;
        // 停放在野外时提供的掩护（§3）
        public float fieldDockFillPercent = 0.5f;

        // 核心提供的能力，效果等同写在核心 CompProperties_ExosuitModule.capabilities 里（§2.1）
        public List<CapabilityProps> grantedCapabilities = null;

        // 不写 C# 也能做的上下机效果（§2.8）
        public ThoughtDef thoughtOnGearUp = null;
        public ThoughtDef thoughtOnGearDown = null;
        public HediffDef hediffWhilePiloting = null;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string e in base.ConfigErrors()) yield return e;
            if (grantedCapabilities != null)
            {
                foreach (CapabilityProps p in grantedCapabilities)
                {
                    if (p == null) continue;
                    foreach (string e in p.ConfigErrors(null)) yield return e;
                }
            }
        }
    }
}
