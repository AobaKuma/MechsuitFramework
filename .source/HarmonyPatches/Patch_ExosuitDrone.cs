using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Exosuit
{
    // 让非人形的无人机可以像殖民者一样被选取、征召和下令（§6.1）。
    // 借用「殖民地亚人由玩家控制」这个属性：原版的 Gizmo、右键菜单和攻击命令都接受它，但不会因此有心情、社交或工作分页。
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.IsColonySubhumanPlayerControlled), MethodType.Getter)]
    internal static class Patch_Drone_PlayerControlled
    {
        public static void Postfix(Pawn __instance, ref bool __result)
        {
            if (!__result && DroneUtility.IsDrone(__instance) && __instance.Spawned && __instance.Faction?.IsPlayer == true) __result = true;
        }
    }

    // 给征召控制器和能力追踪器，拿掉动物才有的训练
    [HarmonyPatch(typeof(PawnComponentsUtility), nameof(PawnComponentsUtility.AddAndRemoveDynamicComponents))]
    internal static class Patch_Drone_Components
    {
        public static void Postfix(Pawn pawn, bool actAsIfSpawned)
        {
            if (!DroneUtility.IsDrone(pawn)) return;
            pawn.training = null;
            // 原版不会给这个种族能力追踪器，模块（穿戴物）附带的能力就不会出现
            pawn.abilities ??= new Pawn_AbilityTracker(pawn);
            if (pawn.Faction?.IsPlayer != true)
            {
                pawn.drafter = null;
            }
            else if ((pawn.Spawned || actAsIfSpawned) && pawn.drafter == null)
            {
                pawn.drafter = new Pawn_DraftController(pawn);
            }
        }
    }

    // 殖民者列：只在征召时出现
    [HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.Drafted), MethodType.Setter)]
    internal static class Patch_Drone_Drafted
    {
        public static void Postfix(Pawn_DraftController __instance)
        {
            if (DroneUtility.IsDrone(__instance.pawn)) Find.ColonistBar?.MarkColonistsDirty();
        }
    }

    [HarmonyPatch(typeof(ColonistBar), "CheckRecacheEntries")]
    internal static class Patch_Drone_ColonistBar
    {
        // 只在殖民者列重算时附加，时间表等其他使用者看不到无人机
        public static bool recaching;

        public static void Prefix() => recaching = true;

        public static void Finalizer() => recaching = false;
    }

    [HarmonyPatch(typeof(MapPawns), nameof(MapPawns.ColonySubhumansControllable), MethodType.Getter)]
    internal static class Patch_Drone_MapPawns
    {
        public static void Postfix(MapPawns __instance, ref List<Pawn> __result)
        {
            if (!Patch_Drone_ColonistBar.recaching) return;
            List<Pawn> list = null;
            foreach (Pawn p in __instance.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (DroneUtility.IsDrone(p) && p.Drafted) (list ??= [.. __result]).Add(p);
            }
            if (list != null) __result = list;
        }
    }

    // 右键菜单：无人机只能移动和攻击
    [HarmonyPatch(typeof(FloatMenuOptionProvider), nameof(FloatMenuOptionProvider.SelectedPawnValid))]
    internal static class Patch_Drone_FloatMenu
    {
        public static void Postfix(FloatMenuOptionProvider __instance, Pawn pawn, ref bool __result)
        {
            if (__result && DroneUtility.IsDrone(pawn)
                && __instance is not (FloatMenuOptionProvider_DraftedMove or FloatMenuOptionProvider_DraftedAttack)) __result = false;
        }
    }

    // 穿戴物的武器按钮（火箭巢、导弹等模块）只接受殖民者，无人机会显示「无法命令非受控角色」。
    // 只放行这一处：IsColonistPlayerControlled 全面放行的话，下机、交给 AI 等驾驶员按钮也会出现在无人机上。
    [HarmonyPatch(typeof(CompApparelVerbOwner), "CreateVerbTargetCommand")]
    internal static class Patch_Drone_ApparelVerbCommand
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled));
            bool replaced = false;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(original))
                {
                    replaced = true;
                    ci.opcode = OpCodes.Call;
                    ci.operand = AccessTools.Method(typeof(Patch_Drone_ApparelVerbCommand), nameof(Controlled));
                }
                yield return ci;
            }
            if (!replaced) Log.Warning("[Exosuit] CompApparelVerbOwner.CreateVerbTargetCommand has changed; unmanned frames cannot be ordered to fire module weapons.");
        }

        public static bool Controlled(Pawn pawn)
        {
            return pawn.IsColonistPlayerControlled || (DroneUtility.IsDrone(pawn) && pawn.IsColonySubhumanPlayerControlled);
        }
    }

    // 无人机不能离开地图
    [HarmonyPatch(typeof(CaravanExitMapUtility), nameof(CaravanExitMapUtility.CanExitMapAndJoinOrCreateCaravanNow))]
    internal static class Patch_Drone_ExitMap
    {
        public static bool Prefix(Pawn pawn, ref bool __result)
        {
            if (!DroneUtility.IsDrone(pawn)) return true;
            __result = false;
            return false;
        }
    }

    // 无人机没有生命：以任何方式「死亡」都等于核心瘫痪，机体留下来可以拖回
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Kill))]
    [HarmonyPriority(Priority.First)]
    internal static class Patch_Drone_Kill
    {
        public static bool Prefix(Pawn __instance)
        {
            if (!DroneUtility.IsDrone(__instance) || !__instance.Spawned) return true;
            if (!__instance.TryGetExosuitCore(out Exosuit_Core core)) return true;
            core.DisableFrame();
            return false;
        }
    }

    // 没有 story 的无人机沿用假人的体型计算头部位置
    [HarmonyPatch(typeof(PawnRenderer), nameof(PawnRenderer.BaseHeadOffsetAt))]
    internal static class Patch_Drone_HeadOffset
    {
        public static bool Prefix(Rot4 rotation, Pawn ___pawn, ref Vector3 __result)
        {
            if (!DroneUtility.IsDrone(___pawn)) return true;
            Vector2 offset = BodyTypeDefOf.Male.headOffset;
            float x = rotation == Rot4.East ? offset.x : rotation == Rot4.West ? -offset.x : 0f;
            __result = new Vector3(x, 0f, offset.y);
            return false;
        }
    }

    // AI 核心给穿戴者的属性加成：无人机用 statOffsets，驾驶员用 pilotedStatOffsets
    [HarmonyPatch(typeof(StatWorker), nameof(StatWorker.StatOffsetFromGear))]
    internal static class Patch_Unmanned_StatOffset
    {
        public static void Postfix(Thing gear, StatDef stat, ref float __result)
        {
            if (gear is Exosuit_Core core) __result += CapabilityWorker_Unmanned.StatOffset(core, stat);
        }
    }

    // 模块的渲染节点（含子节点）是给人形写的，预设「仅限人形」；穿在无人机上照样要画
    [HarmonyPatch(typeof(PawnRenderTree), nameof(PawnRenderTree.ShouldAddNodeToTree))]
    internal static class Patch_Drone_RenderNodes
    {
        public static void Postfix(PawnRenderNodeProperties props, Pawn ___pawn, ref bool __result)
        {
            if (props != null && DroneUtility.IsDrone(___pawn)) __result = props.pawnType != PawnRenderNodeProperties.RenderNodePawnType.NonHumanlikeOnly;
        }
    }
}
