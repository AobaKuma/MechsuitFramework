// 当白昼倾坠之时
using RimWorld;
using System.Collections.Generic;
using Verse;
using System.Linq;
using LudeonTK;
using Verse.AI.Group;

namespace Exosuit
{
    public static class DebugActionsMech
    {
        private const bool DebugLog = true;
        private static void DLog(string message)
        {
            if (DebugLog)
                Verse.Log.Message(message);
        }
        // 护甲模型（§8.3）：每组护甲 / 穿甲各打 1000 次 10 点伤害，比较预览表的期望值和实际结果
        [DebugAction("Mechsuit", "Simulate armor model (1000 hits)", false, false, false, false, false, 0, false, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void SimulateArmorModel()
        {
            const int Hits = 1000;
            const float Damage = 10f;
            (float armor, float pen)[] rows = [(1.0f, 0.15f), (1.0f, 0.35f), (1.6f, 0.15f), (1.6f, 0.35f), (1.6f, 0.6f), (2.2f, 0.15f), (2.2f, 0.35f), (2.2f, 0.6f)];
            Pawn any = Find.CurrentMap.mapPawns.AllPawnsSpawned.FirstOrDefault();
            float minWear = ExosuitSettings.Instance.minStructureWear;
            System.Text.StringBuilder sb = new($"[Exosuit] Armor simulation: {Hits} hits of {Damage} damage each (mode {ExosuitSettings.Instance.armorMode})\n");
            foreach ((float armor, float pen) in rows)
            {
                float balanced = 0f;
                for (int i = 0; i < Hits; i++) balanced += ExosuitArmorModel.ApplyBalanced(Damage, armor, pen);
                float original = 0f;
                if (any != null)
                {
                    for (int i = 0; i < Hits; i++)
                    {
                        float amount = Damage;
                        DamageDef def = DamageDefOf.Bullet;
                        float effective = pen * 2f > armor && Rand.Chance(0.25f) ? armor / 2f : armor;
                        ArmorUtility.ApplyArmor(ref amount, pen, effective, null, ref def, any, out _);
                        original += amount;
                    }
                }
                sb.AppendLine($"armor {armor:P0} / AP {pen:P0}: original expected {ExosuitArmorModel.OriginalOdds(armor, pen).ExpectedFraction(0f) * Damage:F2}, simulated {original / Hits:F2}"
                    + $" | balanced expected {ExosuitArmorModel.BalancedOdds(armor, pen).ExpectedFraction(minWear) * Damage:F2}, simulated {balanced / Hits:F2}");
            }
            Log.Message(sb.ToString());
        }

        [DebugAction("Mechsuit", "Spawn Hostile Ammo Dragoon", false, false, false, false, false, 0, false, actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void SpawnHostileAmmoDragoon()
        {
            // 使用 CE 补丁定义的测试兵种
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("DMS_Squad_ArmyDragoon_TEST_Ammo") ?? PawnKindDef.Named("DMS_Squad_ArmyDragoon");
            Faction faction = Find.FactionManager.AllFactions.FirstOrDefault(f => f.HostileTo(Faction.OfPlayer) && f.def.humanlikeFaction) 
                           ?? Find.FactionManager.FirstFactionOfDef(FactionDefOf.AncientsHostile);

            PawnGenerationRequest request = new PawnGenerationRequest(kind, faction, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true, allowDead: false, allowDowned: false, canGeneratePawnRelations: false, mustBeCapableOfViolence: true);
            Pawn pawn = PawnGenerator.GeneratePawn(request);
            
            GenSpawn.Spawn(pawn, UI.MouseCell(), Find.CurrentMap);

            // 强制分配攻击任务，防止其离开地图
            Lord lord = LordMaker.MakeNewLord(faction, new LordJob_AssaultColony(faction, canKidnap: false, canTimeoutOrFlee: false), Find.CurrentMap, new List<Pawn> { pawn });
            
            DLog($"[Mechsuit] Debug: 已生成敌对单位 ({kind.defName}). 派系: {faction.Name}, 任务: 进攻殖民地");
        }
        
        [DebugAction("Mechsuit", "Check Apparel Comps", false, false, false, false, false, 0, false, actionType = DebugActionType.ToolMap, allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void CheckApparelComps()
        {
            foreach (Thing thing in Find.CurrentMap.thingGrid.ThingsAt(UI.MouseCell()))
            {
                if (thing is Pawn p)
                {
                    foreach (var apparel in p.apparel.WornApparel)
                    {
                        DLog($"[Mechsuit] Apparel: {apparel.def.defName}, Comps: {string.Join(", ", apparel.AllComps.Select(c => c.GetType().Name))}");
                    }
                }
            }
        }
    }
}
