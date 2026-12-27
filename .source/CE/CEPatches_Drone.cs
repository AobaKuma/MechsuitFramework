using System;
using System.Collections.Generic;
using System.Reflection;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit.CE
{
    // CE 只给「玩家控制的殖民者」和「殖民地机械族」显示弹匣与换弹按钮，无人机两者都不是。
    // 射击模式按钮只看派系，不需要处理。按钮由 CompPawnGizmo 取得（见 UnmannedDrone.xml）。
    [HarmonyPatch(typeof(CompAmmoUser), nameof(CompAmmoUser.CompGetGizmosExtra))]
    internal static class CEPatches_Drone
    {
        // CE 自己的联机同步入口；没有时退回同一个动作的公开方法
        private static readonly MethodInfo syncedReload = AccessTools.Method(typeof(CompAmmoUser), "SyncedTryStartReload");

        public static void Postfix(CompAmmoUser __instance, ref IEnumerable<Gizmo> __result)
        {
            Pawn drone = __instance.Wielder;
            if (DroneUtility.IsDrone(drone) && drone.Spawned && drone.Faction == Faction.OfPlayer) __result = AmmoGizmos(__instance, __result);
        }

        private static IEnumerable<Gizmo> AmmoGizmos(CompAmmoUser user, IEnumerable<Gizmo> original)
        {
            bool given = false;
            foreach (Gizmo g in original)
            {
                given |= g is Command_Reload;
                yield return g;
            }
            if (given) yield break;

            yield return new GizmoAmmoStatus { compAmmo = user };
            yield return new Command_Reload
            {
                compAmmo = user,
                action = syncedReload == null ? user.TryStartReload : (Action)Delegate.CreateDelegate(typeof(Action), user, syncedReload),
                defaultLabel = user.HasMagazine ? "CE_ReloadLabel".Translate().Resolve() : "",
                defaultDesc = "CE_ReloadDesc".Translate(),
                icon = user.SelectedAmmo?.uiIcon ?? ContentFinder<Texture2D>.Get("UI/Buttons/Reload"),
            };
        }
    }
}
