using System.Collections.Generic;
using HarmonyLib;
using Verse;

namespace Exosuit
{
    /// <summary>
    /// 旧存档的筛选器里还有已移除的 Corpse_Dummy、Meat_Dummy 等 def（见 ExosuitMod），读出来会变成一个 null 留在清单里，
    /// 之后 ThingFilter.BestThingRequest 会 NRE，用到它的账单就坏了。读档时把 null 去掉。
    /// </summary>
    [HarmonyPatch(typeof(ThingFilter), nameof(ThingFilter.ExposeData))]
    internal static class ThingFilter_ExposeData
    {
        private static void Postfix(HashSet<ThingDef> ___allowedDefs)
        {
            if (Scribe.mode == LoadSaveMode.LoadingVars) ___allowedDefs?.Remove(null);
        }
    }
}
