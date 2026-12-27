using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Docs.Samples;

// The samples of maps.md, memory.md, design.md and the READMEs, which are read on GitHub and NuGet too and so hold their
// code themselves: DocsTests finds each of them here (the README's whole bot and its script in HowTo).
internal static class Library
{
    public static void Maps()
    {
        using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");

        GeneratedAct act = game.Maps.Generate(seed: 0x3607656c, Difficulty.Hell, ActId.Act2);

        foreach (MapLevel level in act.Levels)
        {
            var name = game.Data.Localization.GetLevelName(level.Id);
            Console.WriteLine($"{level.Id} {name}: {level.Rooms.Count} rooms at {level.Bounds}");
        }

        MapLevel canyon = act[AreaId.CanyonOfTheMagi];
        foreach (LevelExit exit in canyon.Exits)
        {
            var good = exit.Destination == act.StaffTomb ? " (the true tomb)" : "";
            Console.WriteLine($"exit to {exit.Destination} at {exit.Position}{good}");
        }

        CollisionMap collision = canyon.Collision!;
        bool walkable = collision.IsWalkable(new Point(120, 80));

        // World subtiles, as a running game reports positions, and paths across levels that touch.
        MapLevel town = act[AreaId.LutGholein], desert = act[AreaId.RockyWaste];
        var grid = new MapGrid(town, desert);
        Point way = desert.ToWorld(desert.Exits[0].Position);
        IReadOnlyList<Point>? path = grid.FindPath(town.ToWorld(new Point(100, 100)), way);
    }

    public static MapGenerator MapsOf(GameInstall game)
    {
        var maps = new MapGenerator(game.Data);
        return maps;
    }

    public static void Memory()
    {
        using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
        using var process = GameProcess.Attach();                // the first process that loaded d2r.exe (Windows)
        var reader = new GameReader(process, game.Data);          // scans the game code for the offsets

        GameSnapshot snapshot = reader.ReadSnapshot();
        if (snapshot.Player is { } player)
        {
            Console.WriteLine($"{player.Name} ({player.Class}, level {player.Level}) in {player.Area} at {player.Position}");
            Console.WriteLine($"life {player.LifePercent}%, {snapshot.Enemies.Count()} enemies, nearest first");
            var potion = snapshot.Inventory.Belt.FindPotion(PotionType.Healing);
            var teleport = snapshot.KeyBindings.FindSkill(SkillId.Teleport);
        }

        // Focused reads, when a whole snapshot is not needed:
        IReadOnlyList<Monster> monsters = reader.ReadMonsters();
        bool inGame = reader.IsInGame();

        Inventory inventory = reader.ReadInventory();
        var describer = new ItemDescriber(game.Data);
        foreach (Item item in inventory.InLocation(ItemLocation.Equipped))
        {
            ItemDescription told = describer.Describe(item, socketed: [.. inventory.Items.Where(i => i.SocketedIn == item.Id)]);
            Console.WriteLine($"{told.Name} ({told.Base}, {item.Quality})");
            foreach (var fact in told.Facts)
                Console.WriteLine($"  {fact.Text}");
            foreach (var modifier in told.Modifiers)
                Console.WriteLine($"  {modifier}");
        }

        int fireResistance = inventory.InLocation(ItemLocation.Equipped).Sum(i => i.GetStat(StatId.FireResist) ?? 0);
        var unidentified = inventory.InLocation(ItemLocation.Inventory).Where(i => !i.IsIdentified);

        foreach (Item item in inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash))
            Console.WriteLine($"{item.Class} ({item.Quality}) at {item.Position}");
        Console.WriteLine($"{inventory.StashGold.Sum()} gold in the stash and its shared tabs.");

        foreach (var (skill, points) in reader.ReadMainPlayer()?.Skills ?? new Dictionary<SkillId, SkillPoints>())
            Console.WriteLine($"{skill}: level {points.Level}");

        foreach (var (quest, status) in reader.ReadQuests())
            Console.WriteLine($"{quest}: {(status.IsCompleted() ? "done" : "open")}");

        foreach (Item drop in inventory.InLocation(ItemLocation.Ground))
            Console.WriteLine($"{drop.Class} ({drop.Quality}) on the ground at {drop.Position}");

        if (reader.ReadMapContext() is { } context)
        {
            GeneratedAct act = game.Maps.Generate(context);    // the act the player is in
            MapLevel here = act[context.Area];
            bool walkable = here.Collision!.IsWalkable(new Point(120, 80));
        }
    }

    public static void Readme()
    {
        using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
        GeneratedAct act = game.Maps.Generate(seed: 0x3607656c, Difficulty.Hell, ActId.Act2);
        Console.WriteLine($"Tal Rasha's true tomb is {act.StaffTomb}.");

        using var process = GameProcess.Attach();
        var reader = new GameReader(process, game.Data);
        GameSnapshot snapshot = reader.ReadSnapshot();
        foreach (var monster in snapshot.Enemies.Where(m => m.IsImmune(Element.Fire)))
            Console.WriteLine($"{monster.Id} at {monster.Position} is immune to fire.");
    }

    public static void Design()
    {
        using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
        var act = game.Maps.Generate(seed: 0x1234, Difficulty.Hell, ActId.Act2);
        var name = game.Data.Localization[act.Levels[0].Id];

        using var process = GameProcess.Attach();          // Windows, running D2R
        var reader = new GameReader(process, game.Data);
        GameSnapshot snapshot = reader.ReadSnapshot();
    }
}
