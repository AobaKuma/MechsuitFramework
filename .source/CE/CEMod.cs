// 当白昼倾坠之时
using HarmonyLib;
using Verse;

namespace Exosuit.CE
{
    // CE兼容模块入口
    [StaticConstructorOnStartup]
    public static class CEMod
    {
        private const bool DebugLog = false; // CE模块的调试日志开关
        private static void DLog(string message)
        {
            if (DebugLog)
                Verse.Log.Message($"[Exosuit.CE] {message}");
        }
        static CEMod()
        {
            DLog("CE兼容模块已加载");
            DLog("正在注册生成钩子与数据回调...");
            PawnGenerator_Patch.GenerationHooks.Add(new CEAmmoBackpackHook());
            CEPatches.RegisterMechDataCallbacks();
            DroneUtility.AmmoCheckers.Add(ModuleOutOfAmmo);
            DLog("MechData回调注册完成");
            
            var harmony = new Harmony("Exosuit.CE");
            harmony.PatchAll();
        }

        // 无人机的弹药耗尽判定：弹匣、背包都没有才算打空
        private static bool? ModuleOutOfAmmo(RimWorld.Apparel module, ThingWithComps weapon)
        {
            if (weapon?.TryGetComp<CombatExtended.CompAmmoUser>() is { } user)
            {
                // HasAmmo 只看穿戴者身上的备弹，不含弹匣里的；无人机通常没有备弹，用它会一出击就返航
                return user.UseAmmo && !user.HasAmmoOrMagazine;
            }
            if (module.TryGetComp(out CompTurretAmmo turret))
            {
                return turret.CurrentAmmo <= 0
                    && !(turret.AllowBackpackFeed && CEPatches_Turret.GetBackpackForTurret(turret)?.HasAmmo == true);
            }
            return null;
        }
    }
}
