using DivineRealm.Sim.Ai;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;

/// <summary>
/// How NPC gods grow: plays NPC realms (GodAi with an army) next to a peaceful scripted
/// player, year by year, and prints both every 50 years: age, people, soldiers, the NPC's
/// attack power and the player's defence. Shows whether rivals can raid, and how hard.
///
/// Usage: dotnet run --project tools/BalanceRunner -- --npc 1 [--seeds 4] [--years 600]
/// </summary>
static class NpcReport
{
    public static void Run(GameData data, int seeds, int years)
    {
        foreach (ulong seed in Enumerable.Range(1, seeds).Select(s => (ulong)s))
        {
            Realm npc = NpcGods.Create(data, seed, DateTimeOffset.UnixEpoch);
            Realm player = RealmGenerator.Generate(data, seed + 1000, "Player", DateTimeOffset.UnixEpoch);
            var npcAi = new GodAi(npc.Npc!.MilitaryShare);
            var playerAi = new GodAi();
            Console.WriteLine($"=== {NpcGods.FullName(npc)} (war share {npc.Npc.MilitaryShare:P0}) vs a peaceful player");
            Console.WriteLine($"  {"year",5} {"npc age",9} {"npc ppl",9} {"soldiers",9} {"attack",9}   {"player age",10} {"ppl",9} {"defence",9}");
            for (int year = 1; year <= years; year++)
            {
                npcAi.Act(npc, data);
                playerAi.Act(player, data);
                DivineRealm.Sim.Engine.TickEngine.Advance(npc, data, Realm.TicksPerYear);
                DivineRealm.Sim.Engine.TickEngine.Advance(player, data, Realm.TicksPerYear);
                if (year % 50 != 0) continue;
                string region = BattleSystem.MainRegion(player) ?? "r1";
                Console.WriteLine($"  {year,5} {data.Stage(npc.HighestStage).Name,9} {npc.TotalPopulation,9:N0} {BattleSystem.Soldiers(npc),9:N0} " +
                                  $"{NpcGods.AttackPower(npc, data),9:N0}   {data.Stage(player.HighestStage).Name,10} {player.TotalPopulation,9:N0} " +
                                  $"{BattleSystem.DefencePower(player, data, region),9:N0}");
            }
        }
    }
}
