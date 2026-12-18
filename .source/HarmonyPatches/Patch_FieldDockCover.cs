using HarmonyLib;
using Verse;

namespace Exosuit
{
    // 停放机体的掩护值由核心的 ExosuitExt.fieldDockFillPercent 决定，不是固定的 def 数值（§3）
    [HarmonyPatch(typeof(CoverUtility), nameof(CoverUtility.BaseBlockChance), [typeof(Thing)])]
    internal static class Patch_CoverUtility_BaseBlockChance
    {
        static void Postfix(Thing thing, ref float __result)
        {
            if (thing is Building_FieldDock dock) __result = dock.CoverPercent;
        }
    }
}
