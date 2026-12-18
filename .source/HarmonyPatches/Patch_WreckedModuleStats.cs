// 当白昼倾坠之时
using HarmonyLib;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 完全损坏的模块不再提供装备加成（§7.1）。
    // 原版没有「数值越高越好」的标记，所以只拿掉正向加成、保留负向惩罚：坏掉的零件不会因此变成增益。
    [HarmonyPatch(typeof(StatWorker), nameof(StatWorker.StatOffsetFromGear))]
    internal static class Patch_StatWorker_StatOffsetFromGear_Wrecked
    {
        static void Postfix(Thing gear, ref float __result)
        {
            if (__result > 0f && gear is Apparel && gear.IsWreckedModule())
            {
                __result = 0f;
            }
        }
    }
}
