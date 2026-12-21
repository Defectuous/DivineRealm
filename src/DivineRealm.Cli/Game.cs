using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using DivineRealm.Sim.Time;

namespace DivineRealm.Cli;

/// <summary>
/// The interactive game: holds the current realm, reads commands, and prints results.
/// All game rules live in DivineRealm.Sim; this class only translates text to actions.
/// </summary>
internal sealed class Game
{
    private readonly GameData _data;
    private readonly string _savePath;
    private Realm _realm;

    // Command name → handler. A handler gets the words after the command.
    // C# vs Python: Action<string[]> is the type of "a function taking a string[] and
    // returning nothing", like Callable[[list[str]], None].
    private readonly Dictionary<string, Action<string[]>> _commands;
    private readonly Dictionary<string, string> _aliases;

    public Game(GameData data, Realm realm, string savePath)
    {
        _data = data;
        _realm = realm;
        _savePath = savePath;

        _commands = new Dictionary<string, Action<string[]>>
        {
            ["help"] = _ => Help(),
            ["status"] = _ => Status(),
            ["regions"] = _ => Regions(),
            ["region"] = RegionDetail,
            ["settlements"] = _ => Settlements(),
            ["settlement"] = SettlementDetail,
            ["ascend"] = Ascend,
            ["army"] = _ => Army(),
            ["shop"] = Shop,
            ["buy"] = Buy,
            ["inventory"] = _ => Inventory(),
            ["place"] = Place,
            ["sell"] = Sell,
            ["commands"] = _ => Commands(),
            ["command"] = Command,
            ["formation"] = Formation,
            ["speed"] = Speed,
            ["advance"] = Advance,
            ["log"] = Log,
            ["save"] = _ => { Save(); Ui.Good($"Saved to {Path.GetFullPath(_savePath)}"); },
        };
        _aliases = new Dictionary<string, string>
        {
            ["?"] = "help", ["h"] = "help", ["s"] = "status", ["st"] = "status",
            ["r"] = "regions", ["map"] = "regions", ["towns"] = "settlements", ["t"] = "settlements",
            ["inv"] = "inventory", ["i"] = "inventory", ["cmd"] = "command", ["a"] = "advance", ["adv"] = "advance",
        };
    }

    // ================================================================ Main loop

    public void Run()
    {
        CatchUp(startup: true);
        Status();
        Ui.Dim("Type 'help' for commands.");

        while (true)
        {
            Console.WriteLine();
            Ui.Write($"[{Realm.FormatTick(_realm.Tick)} | {_realm.Coins:N0} coins] > ", ConsoleColor.DarkYellow);
            string? line = Console.ReadLine();
            if (line is null) break; // end of input (Ctrl+Z / Ctrl+D)

            string[] words = line.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;

            string name = _aliases.GetValueOrDefault(words[0], words[0]);
            if (name is "quit" or "exit" or "q") break;

            // Real time keeps flowing while you play: catch up before every command.
            CatchUp(startup: false);

            if (_commands.TryGetValue(name, out Action<string[]>? handler))
            {
                try
                {
                    handler(words[1..]); // words[1..] is a slice, like words[1:] in Python
                }
                catch (Exception ex) // keep the game running if a handler has a bug
                {
                    Ui.Bad($"Error: {ex.Message}");
                }
                Save();
            }
            else
            {
                Ui.Bad($"Unknown command '{words[0]}'. Type 'help'.");
            }
        }

        Save();
        Ui.Dim("Your realm keeps living while you're away. Farewell, god.");
    }

    private void Save() => RealmSerializer.Save(_realm, _savePath);

    private void CatchUp(bool startup)
    {
        CatchUpResult result = TimeController.CatchUp(_realm, _data, DateTimeOffset.UtcNow);
        if (result.Ticks == 0 && result.SpeedCost == 0) return;

        if (startup)
        {
            Ui.Title($"While you were away ({FormatDuration(result.RealTime)})");
            Ui.Info($"{result.Ticks:N0} seasons passed in your realm.");
            if (result.Capped) Ui.Dim($"(Catch-up is capped at {_data.Balance.MaxOfflineDays} days or {_data.Balance.MaxCatchUpSeasons:N0} seasons.)");
        }
        else if (result.Ticks > 0)
        {
            Ui.Dim($"({result.Ticks} season(s) passed in real time.)");
        }

        if (result.SpeedCost > 0) Ui.Dim($"Faster time used {result.SpeedCost:N0} coins of faith.");
        PrintEntries(result.Entries, startup ? 20 : 8);
        if (result.Ticks > 0) Save();
    }

    // ================================================================ Info screens

    private void Help()
    {
        Ui.Title("Commands");
        (string, string)[] lines =
        [
            ("status (s)", "Realm overview"),
            ("regions (r)", "List regions; 'region r2' for detail"),
            ("settlements (t)", "List settlements; 'settlement s1' for detail and next-stage needs"),
            ("ascend <settlement>", "Bless a ready settlement into its next stage (costs coins)"),
            ("army", "Army units and power"),
            ("shop [category]", "Browse cards: plant, creature, livestock, building, training, weapon"),
            ("buy <item> [qty]", "Buy cards, e.g. 'buy berry_thicket'"),
            ("inventory (i)", "Your cards and resources"),
            ("place <item> <target>", "Place a card: region (r1) / settlement (s1) / unit (u1)"),
            ("sell <id> [qty|all]", "Sell resources, or unused cards for half price"),
            ("commands", "List divine commands"),
            ("command <id> [target]", "Issue a command, e.g. 'command focus_farming s1'"),
            ("formation <unit> <id>", "Set an army unit's formation"),
            ("speed [x]", "Show or set time speed (x1, x2, x5, ...)"),
            ("advance <years> (a)", "SANDBOX: run years instantly (for testing)"),
            ("log [n]", "Recent history"),
            ("save / quit", "Save; save and exit"),
        ];
        foreach ((string cmd, string text) in lines)
            Ui.Field(cmd, text, 24);
        Ui.Dim("Time passes in real time: 1 season per real hour at x1 (6 realm years per real day).");
    }

    private void Status()
    {
        Dictionary<string, Modifiers> mods = ModifierCalculator.Compute(_realm, _data);
        double faith = RealmStats.FaithPerDay(_realm, _data, mods);

        Ui.Title($"The Realm of {_realm.Name}");
        Ui.Field("Time", $"{Realm.FormatTick(_realm.Tick)}   speed x{_realm.SpeedMultiplier}");
        Ui.Field("Coins", $"{_realm.Coins:N0}");

        string demigod = _realm.DemigodSinceTick is not null
            ? "  ★ DEMIGOD"
            : $"  (Demigod at {_data.Balance.DemigodFaithPerDay:N0}/day)";
        Ui.Field("Faith", $"{faith:N1} coins/day at x1, {RealmStats.CoinsPerRealDay(_realm, _data):N1}/day at x{_realm.SpeedMultiplier}{demigod}");
        Ui.Field("Size", $"{_realm.AreaKm2:N0} km² in {_realm.Regions.Count} regions");
        Ui.Field("Talent", TalentText(_realm.Talent));
        if (_realm.HiddenTalent is not null)
            Ui.Field("Hidden talent", _realm.DemigodSinceTick is not null ? TalentText(_realm.HiddenTalent) : "??? (something stirs in your realm)");
        Ui.Field("Believers", $"{Ui.Num(_realm.TotalPopulation)} in {_realm.Settlements.Count} settlement(s); most advanced: {_data.Stage(_realm.HighestStage).Name}");
        Ui.Field("Army", $"{_realm.Army.Sum(u => u.Count):N0} soldiers, power {RealmStats.ArmyPower(_realm, _data):N0}");

        if (_realm.Settlements.Count == 0)
        {
            Ui.Bad("You have no believers left. Your realm is silent. (Type 'quit', then delete the save to start over.)");
            return;
        }

        SettlementTable(mods);

        if (_realm.ActiveCommands.Count > 0)
        {
            Console.WriteLine();
            foreach (ActiveCommand c in _realm.ActiveCommands)
                Ui.Dim($"  Command \"{_data.CommandsById[c.CommandId].Name}\" on {TargetName(c.TargetId)} until {Realm.FormatTick(c.ExpiresAtTick)}");
        }

        // Settlements waiting for the god's blessing come first: they can't advance without it.
        bool anyReady = false;
        foreach (Settlement s in _realm.Settlements)
        {
            CivStage? ready = ExpansionSystem.NextStage(_realm, s);
            if (ready is null || ExpansionSystem.MissingRequirements(_realm, _data, s).Count > 0) continue;
            StageDef stage = _data.Stage(ready.Value);
            Ui.Line($"\n✦ {s.Name} is ready for the {stage.Name} age. Bless it: ascend {s.Id}  ({RealmStats.BlessingCostText(_realm, _data, s, ready.Value)})", ConsoleColor.Magenta);
            anyReady = true;
        }
        if (anyReady) return;

        // Otherwise point the player at the next goal.
        Settlement biggest = _realm.Settlements.MaxBy(s => s.Population)!;
        List<string> missing = ExpansionSystem.MissingRequirements(_realm, _data, biggest);
        CivStage? next = ExpansionSystem.NextStage(_realm, biggest);
        if (next is not null && missing.Count > 0)
            Ui.Dim($"\n{biggest.Name} → {_data.Stage(next.Value).Name} needs: {string.Join("; ", missing)}");
    }

    private void SettlementTable(Dictionary<string, Modifiers> mods)
    {
        Console.WriteLine();
        Ui.Line($"  {"id",-4} {"name",-18} {"region",-20} {"people",9} {"stage",-11} {"food",9} {"stability",-11} {"faith/day",10}", ConsoleColor.Gray);
        foreach (Settlement s in _realm.Settlements)
        {
            Region region = _realm.FindRegion(s.RegionId)!;
            double faith = RealmStats.SettlementFaithPerDay(s, _data, mods[s.RegionId]);
            Console.WriteLine($"  {s.Id,-4} {Trim(s.Name, 18),-18} {Trim(region.Name, 20),-20} {Ui.Num(s.Population),9} {_data.Stage(s.Stage).Name,-11} {Ui.Num(s.FoodStock),9} {Ui.Bar(s.Stability),-11} {faith,10:N1}");
        }
    }

    private void Regions()
    {
        Ui.Title("Regions");
        Ui.Line($"  {"id",-4} {"name",-22} {"biome",-10} {"km²",9} {"vegetation",-11} {"people",8}  neighbours", ConsoleColor.Gray);
        foreach (Region r in _realm.Regions)
        {
            double capacity = _data.Biome(r.Biome).VegetationPerKm2 * r.AreaKm2;
            double people = _realm.Settlements.Where(s => s.RegionId == r.Id).Sum(s => s.Population);
            Console.WriteLine($"  {r.Id,-4} {Trim(r.Name, 22),-22} {r.Biome,-10} {r.AreaKm2,9:N0} {Ui.Bar(r.Vegetation / capacity),-11} {Ui.Num(people),8}  {string.Join(", ", r.NeighborIds)}");
        }
        Ui.Dim("Use 'region <id>' for wildlife and buildings.");
    }

    private void RegionDetail(string[] args)
    {
        Region? r = args.Length > 0 ? _realm.FindRegion(args[0]) : null;
        if (r is null) { Ui.Bad("Usage: region <id>   (see 'regions')"); return; }

        BiomeDef biome = _data.Biome(r.Biome);
        double capacity = biome.VegetationPerKm2 * r.AreaKm2;
        Ui.Title($"{r.Name} ({r.Id})");
        Ui.Field("Biome", $"{r.Biome}  (farm yield ×{biome.FarmYield})");
        Ui.Field("Area", $"{r.AreaKm2:N0} km²");
        Ui.Field("Vegetation", $"{Ui.Bar(r.Vegetation / capacity)} {r.Vegetation / capacity:P0}");
        Ui.Field("Neighbours", string.Join(", ", r.NeighborIds.Select(id => $"{id} {_realm.FindRegion(id)!.Name}")));

        Ui.Line("\n  Wildlife", ConsoleColor.Gray);
        foreach (SpeciesPopulation p in _realm.Species.Where(p => p.RegionId == r.Id))
        {
            SpeciesDef def = _data.SpeciesById[p.SpeciesId];
            string tag = def.Diet == Diet.Predator ? " (predator)" : "";
            string count = p.Count > 0 ? Ui.Num(p.Count) : "extinct";
            Console.WriteLine($"    {def.Name + tag,-24} {count,10}  ({p.Count / r.AreaKm2:0.###}/km²)");
        }

        var buildings = _realm.Buildings.Where(b => b.RegionId == r.Id).ToList();
        if (buildings.Count > 0)
        {
            Ui.Line("\n  Buildings", ConsoleColor.Gray);
            foreach (PlacedBuilding b in buildings)
            {
                BuildingDef def = _data.BuildingsById[b.BuildingId];
                string output = def.OutputResourceId is null ? "" : $"  next output {Realm.FormatTick(b.NextOutputTick)}";
                Console.WriteLine($"    {b.Id,-5} {def.Name}{output}");
            }
        }

        Modifiers mods = ModifierCalculator.Compute(_realm, _data)[r.Id];
        var active = Enum.GetValues<EffectType>().Where(t => mods[t] != 0).Select(t => $"{t} {mods[t]:+0.###;-0.###}");
        string effects = string.Join(", ", active);
        if (effects.Length > 0) Ui.Dim($"\n  Active effects: {effects}");
    }

    private void Settlements()
    {
        Ui.Title("Settlements");
        SettlementTable(ModifierCalculator.Compute(_realm, _data));
        Ui.Dim("Use 'settlement <id>' for detail and what the next stage needs.");
    }

    private void SettlementDetail(string[] args)
    {
        Settlement? s = args.Length > 0 ? _realm.FindSettlement(args[0]) : null;
        if (s is null) { Ui.Bad("Usage: settlement <id>   (see 'settlements')"); return; }

        var ctx = new TickContext(_realm, _data, new Sim.Core.Pcg32(0)); // just for crowding numbers
        Region region = _realm.FindRegion(s.RegionId)!;
        Ui.Title($"{s.Name} ({s.Id})");
        Ui.Field("Region", $"{region.Name} ({region.Id}, {region.Biome})");
        Ui.Field("Population", $"{s.Population:N0}   crowding {ctx.Crowding(s):P0} of housing");
        Ui.Field("Stage", _data.Stage(s.Stage).Name);
        Ui.Field("Food stock", $"{s.FoodStock:N0}  (eats ~{s.Population * _data.Balance.FoodPerPersonPerSeason:N0}/season)");
        Ui.Field("Stability", $"{Ui.Bar(s.Stability)} {s.Stability:P0}");
        Ui.Field("Knowledge", $"{s.Knowledge:N0}");
        Ui.Field("Training", s.TrainingId is null ? "none" : _data.TrainingsById[s.TrainingId].Name);

        var herds = _realm.Herds.Where(h => h.SettlementId == s.Id && h.Count >= 1).ToList();
        if (herds.Count == 0)
            Ui.Field("Livestock", "none (buy livestock in the shop so believers hunt less)");
        foreach (Herd h in herds)
        {
            LivestockDef def = _data.LivestockById[h.LivestockId];
            Ui.Field(h == herds[0] ? "Livestock" : "", $"{h.Count:N0} {def.Name} (room for {s.Population * def.HeadsPerPerson:N0})");
        }

        CivStage? next = ExpansionSystem.NextStage(_realm, s);
        List<string> missing = ExpansionSystem.MissingRequirements(_realm, _data, s);
        if (next is null) Ui.Dim($"\n{missing.FirstOrDefault()}");
        else if (missing.Count == 0)
            Ui.Line($"\n✦ Ready for the {_data.Stage(next.Value).Name} age. Bless it: ascend {s.Id}  ({RealmStats.BlessingCostText(_realm, _data, s, next.Value)})", ConsoleColor.Magenta);
        else Ui.Info($"\nTo become {_data.Stage(next.Value).Name}: {string.Join("; ", missing)}, then your blessing ({RealmStats.BlessingCostText(_realm, _data, s, next.Value)})");
    }

    private void Ascend(string[] args)
    {
        if (args.Length == 0) { Ui.Bad("Usage: ascend <settlement>   e.g. ascend s1"); return; }
        Report(GodActions.Ascend(_realm, _data, args[0]));
    }

    private void Army()
    {
        Ui.Title("Army");
        if (_realm.Army.Count == 0)
        {
            Ui.Dim("No soldiers. Place a training card (e.g. hunting_drills) on a settlement to start training them.");
            return;
        }
        Ui.Line($"  {"id",-4} {"name",-24} {"soldiers",8} {"tier",4} {"gear",-14} {"formation",-11} {"power",10}", ConsoleColor.Gray);
        foreach (ArmyUnit u in _realm.Army)
        {
            string gear = u.GearId is null ? "-" : _data.GearById[u.GearId].Name;
            Console.WriteLine($"  {u.Id,-4} {Trim(u.Name, 24),-24} {u.Count,8:N0} {u.Tier,4} {gear,-14} {u.FormationId,-11} {RealmStats.UnitPower(u, _data),10:N0}");
        }
        Ui.Field("\nTotal power", $"{RealmStats.ArmyPower(_realm, _data):N0}");
        Ui.Dim("Raids and defense arrive in a later phase.");
    }

    private void Log(string[] args)
    {
        int count = args.Length > 0 && int.TryParse(args[0], out int n) ? n : 20;
        Ui.Title("Chronicle");
        foreach (ChronicleEntry e in _realm.Chronicle.TakeLast(count))
            Console.WriteLine($"  {Realm.FormatTick(e.Tick),-20} {e.Text}");
    }

    // ================================================================ Shop and cards

    private void Shop(string[] args)
    {
        ItemCategory? filter = null;
        if (args.Length > 0)
        {
            // Accept "plant" or "plants", any case.
            string word = args[0].TrimEnd('s');
            if (Enum.TryParse(word, ignoreCase: true, out ItemCategory parsed)) filter = parsed;
            else { Ui.Bad("Categories: plant, creature, livestock, building, training, weapon"); return; }
        }

        Ui.Title("Divine Shop");
        foreach (var group in _data.ShopItems.Where(i => filter is null || i.Category == filter).GroupBy(i => i.Category))
        {
            Ui.Line($"\n  {group.Key}s  → place on {TargetKind(group.Key)}", ConsoleColor.Gray);
            foreach (ShopItemDef item in group)
            {
                bool locked = _realm.HighestStage < item.MinStage;
                bool affordable = _realm.Coins >= item.Price;
                ConsoleColor color = locked ? ConsoleColor.DarkGray : affordable ? ConsoleColor.White : ConsoleColor.DarkYellow;
                string lockText = locked ? $" [needs {_data.Stage(item.MinStage).Name}]" : "";
                Ui.Line($"    {item.Id,-18} {item.Price,13:N0}  {item.Description}{lockText}", color);
            }
        }
        Ui.Dim("\nBuy with 'buy <id> [qty]'. Grey = locked, yellow = can't afford yet.");
    }

    private void Buy(string[] args)
    {
        if (args.Length == 0) { Ui.Bad("Usage: buy <item> [qty]"); return; }
        int qty = args.Length > 1 && int.TryParse(args[1], out int q) ? q : 1;
        ActionResult result = GodActions.Buy(_realm, _data, args[0], qty);
        Report(result);
        if (result.Success && _data.ShopItemsById.TryGetValue(args[0], out ShopItemDef? item))
            Ui.Dim($"Place it with: place {item.Id} <{TargetKind(item.Category)}>");
    }

    private void Inventory()
    {
        Ui.Title("Inventory");
        if (_realm.Inventory.Cards.Count == 0 && _realm.Inventory.Resources.Count == 0)
        {
            Ui.Dim("Empty. Visit the 'shop'.");
            return;
        }

        // OrderBy keeps the display stable (dictionaries have no guaranteed order).
        foreach ((string id, int count) in _realm.Inventory.Cards.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            ShopItemDef item = _data.ShopItemsById[id];
            Console.WriteLine($"  {count,4}× {item.Name,-20} card   → place {id} <{TargetKind(item.Category)}>");
        }
        foreach ((string id, long amount) in _realm.Inventory.Resources.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            ResourceDef res = _data.ResourcesById[id];
            Console.WriteLine($"  {amount,4}× {res.Name,-20} resource → sell {id} ({res.SellPrice:N0} each)");
        }
    }

    private void Place(string[] args)
    {
        if (args.Length < 2) { Ui.Bad("Usage: place <item> <target>   e.g. place shrine r1"); return; }
        Report(GodActions.Place(_realm, _data, args[0], args[1]));
    }

    private void Sell(string[] args)
    {
        if (args.Length == 0) { Ui.Bad("Usage: sell <resource or card> [qty|all]"); return; }
        string id = args[0];
        long qty = 1;
        if (args.Length > 1)
        {
            if (args[1] == "all")
                qty = _data.ResourcesById.ContainsKey(id) ? _realm.Inventory.ResourceAmount(id) : _realm.Inventory.CardCount(id);
            else if (!long.TryParse(args[1], out qty)) { Ui.Bad("Quantity must be a number or 'all'."); return; }
        }
        Report(GodActions.Sell(_realm, _data, id, qty));
    }

    // ================================================================ Commands, time, army

    private void Commands()
    {
        Ui.Title("Divine Commands");
        foreach (CommandDef c in _data.Commands)
        {
            bool locked = _realm.HighestStage < c.MinStage;
            string target = c.Target switch
            {
                CommandTarget.Region => " <region>",
                CommandTarget.Settlement => " <settlement>",
                _ => "",
            };
            string usage = $"{c.Id}{target}";
            Ui.Line($"  {usage,-32} {c.Cost,7:N0}  {c.Description}", locked ? ConsoleColor.DarkGray : ConsoleColor.White);
        }
        Ui.Dim("\nIssue with 'command <id> [target]'. Believers otherwise follow their own priorities.");
    }

    private void Command(string[] args)
    {
        if (args.Length == 0) { Ui.Bad("Usage: command <id> [target]   (see 'commands')"); return; }
        Report(GodActions.IssueCommand(_realm, _data, args[0], args.Length > 1 ? args[1] : null));
    }

    private void Formation(string[] args)
    {
        if (args.Length < 2) { Ui.Bad($"Usage: formation <unit> <{string.Join("|", _data.Formations.Select(f => f.Id))}>"); return; }
        Report(GodActions.SetFormation(_realm, _data, args[0], args[1]));
    }

    private void Speed(string[] args)
    {
        if (args.Length == 0)
        {
            Ui.Title("Time Speed");
            foreach (SpeedOptionDef o in _data.Balance.SpeedOptions)
            {
                string current = o.Multiplier == _realm.SpeedMultiplier ? "  ← current" : "";
                string cost = TimeController.SpeedCostText(_realm, _data, o);
                Console.WriteLine($"  x{o.Multiplier,-4} {TimeController.YearsPerRealDay(_data, o.Multiplier),7:N0} realm years/day   {cost}{current}");
            }
            Ui.Dim("Set with 'speed <x>', e.g. 'speed 5'. Faster time is paid with a share of each season's faith.");
            return;
        }
        if (!int.TryParse(args[0].TrimStart('x'), out int x)) { Ui.Bad("Usage: speed <x>   e.g. speed 5"); return; }
        Report(GodActions.SetSpeed(_realm, _data, x));
    }

    private void Advance(string[] args)
    {
        if (args.Length == 0 || !int.TryParse(args[0], out int years) || years <= 0 || years > 10_000)
        {
            Ui.Bad("Usage: advance <years>   (1 to 10,000)");
            return;
        }

        double popBefore = _realm.TotalPopulation;
        long coinsBefore = _realm.Coins;
        CivStage stageBefore = _realm.HighestStage;

        List<ChronicleEntry> entries = TickEngine.Advance(_realm, _data, (long)years * Realm.TicksPerYear);

        Ui.Title($"{years} year(s) pass... (sandbox)");
        PrintEntries(entries, 25);
        Console.WriteLine();
        Ui.Field("Believers", $"{Ui.Num(popBefore)} → {Ui.Num(_realm.TotalPopulation)}");
        Ui.Field("Coins", $"{coinsBefore:N0} → {_realm.Coins:N0}");
        if (_realm.HighestStage != stageBefore)
            Ui.Good($"Your most advanced believers reached the {_data.Stage(_realm.HighestStage).Name} stage!");
    }

    // ================================================================ Helpers

    private void PrintEntries(List<ChronicleEntry> entries, int max)
    {
        foreach (ChronicleEntry e in entries.TakeLast(max))
            Console.WriteLine($"  {Realm.FormatTick(e.Tick),-20} {e.Text}");
        if (entries.Count > max)
            Ui.Dim($"  ... and {entries.Count - max} earlier event(s). See 'log 100'.");
    }

    private static void Report(ActionResult result)
    {
        if (result.Success) Ui.Good(result.Message);
        else Ui.Bad(result.Message);
    }

    private string TalentText(RealmTalent talent) =>
        _data.TalentsById.TryGetValue(talent.TalentId, out TalentDef? def)
            ? $"{def.Name} ({talent.Grade}, +{_data.Balance.TalentGradeBonusPct[(int)talent.Grade]}%): {def.Description}"
            : $"{talent.TalentId} ({talent.Grade})";

    private string TargetName(string? id)
    {
        if (id is null) return "the realm";
        return _realm.FindSettlement(id)?.Name ?? _realm.FindRegion(id)?.Name ?? id;
    }

    private static string TargetKind(ItemCategory category) => category switch
    {
        ItemCategory.Training or ItemCategory.Livestock => "settlement",
        ItemCategory.Weapon => "army unit",
        _ => "region",
    };

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static string FormatDuration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{t.TotalDays:0.#} days" : t.TotalHours >= 1 ? $"{t.TotalHours:0.#} hours" : $"{t.TotalMinutes:0} minutes";
}
