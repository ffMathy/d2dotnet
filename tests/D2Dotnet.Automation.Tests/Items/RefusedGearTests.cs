using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>What the game would not let them or the mercenary wear is tried again a level later, not at the next visit.</summary>
public sealed class RefusedGearTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "D2Dotnet-refused", Guid.NewGuid().ToString("N"));

    private static GameDatabase Data => GoldenGame.Install!.Data;

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [GoldenFact]
    public async Task A_refused_ring_waits_for_their_next_level_in_every_later_game()
    {
        var ring = Ring(1);
        var planner = Planner(new RefusedGear(new DataFolder(_folder)));
        Assert.True(planner.Best(Character(64), [ring]).Holds(ring.Id));
        planner.RefuseAtLevel(ring, Character(64));
        Assert.False(planner.Best(Character(64), [ring]).Holds(ring.Id));
        // (A new game: new unit ids. Then a new run of the bot.)
        await planner.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Nightmare));
        var later = ring with { Id = new UnitId(77) };
        Assert.False(planner.Best(Character(64), [later]).Holds(later.Id));
        planner = Planner(new RefusedGear(new DataFolder(_folder)));
        Assert.False(planner.Best(Character(64), [later]).Holds(later.Id));
        // Kept for the levels ahead, and worn as soon as the character has one.
        Assert.True(planner.Best(Character(64), [later], levelsAhead: 1).Holds(later.Id));
        Assert.True(planner.Best(Character(65), [later]).Holds(later.Id));
        // Another ring, another character, the mercenary: not refused.
        Assert.True(planner.Best(Character(64), [Ring(3, life: 41)]).Holds(new UnitId(3)));
        Assert.True(planner.Best(Character(64) with { Name = "Other" }, [later]).Holds(later.Id));
    }

    [GoldenFact]
    public void Their_waits_for_their_level()
    {
        var armour = Ring(1) with { Class = Data.FindItem("plt")!.Id, Info = Data.FindItem("plt") };
        var planner = Planner(new RefusedGear());
        Monster Them(int level, MonsterId kind = MonsterId.Guard) => new() { Id = new UnitId(9), Class = kind, Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Life, 100)]) };
        planner.RefuseAtLevel(armour, Them(63), Character(64));
        Assert.False(planner.BestForMercenary(Them(63), Character(64) with { BaseStats = new StatList([]) }, [armour]).Holds(armour.Id));
        Assert.True(planner.BestForMercenary(Them(64), Character(64) with { BaseStats = new StatList([]) }, [armour]).Holds(armour.Id));
        Assert.True(planner.BestForMercenary(Them(63, MonsterId.Rogue2), Character(64) with { BaseStats = new StatList([]) }, [armour]).Holds(armour.Id));
    }

    [GoldenFact]
    public void What_its_affixes_ask_is_asked_of_them_before_it_is_tried_on()
    {
        // The highest suffix of life a ring rolls, as the game numbers it: from 1 in its own table.
        var table = Data.GetRequiredTable("magicsuffix");
        var row = Enumerable.Range(0, table.RowCount).Where(r => table.GetString(r, 0) != "Expansion").Select((r, n) => (Row: r, Number: n + 1))
            .Where(r => table.GetString(r.Row, "mod1code") == "hp" && table.GetString(r.Row, "mod2code").Length == 0 && table.GetInt32(r.Row, "frequency") > 0
                && Enumerable.Range(1, 7).Any(n => table.GetString(r.Row, $"itype{n}") == "ring")).MaxBy(r => table.GetInt32(r.Row, "levelreq"));
        var asked = table.GetInt32(row.Row, "levelreq");
        Assert.True(asked > 1);
        var affixes = new ItemAffixes(1, 1, 0, 0) { More = [row.Number] };
        foreach (var (quality, wanted) in new[] { (ItemQuality.Rare, asked), (ItemQuality.Crafted, asked + 13), (ItemQuality.Magic, asked) })
        {
            var ring = Ring(1) with { Quality = quality, Affixes = affixes };
            Assert.False(Planner(new RefusedGear()).Best(Character(wanted - 1), [ring]).Holds(ring.Id));
            Assert.True(Planner(new RefusedGear()).Best(Character(wanted), [ring]).Holds(ring.Id));
        }
    }

    private static OutfitPlanner Planner(RefusedGear refused)
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        return new OutfitPlanner(new ItemsGame { Player = Character(64) }.Reader, Data, gear, CharacterProfileProvider.Default, () => Character(64), TimeProvider.System) { Refusals = refused };
    }

    private static MainPlayer Character(int level) => new()
    {
        Class = CharacterClass.Sorceress, IsMainPlayer = true, Name = "Them", Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 40), new Stat(StatId.Dexterity, 40)]),
    };

    private static Item Ring(uint id, int life = 40) => new()
    {
        Id = new UnitId(id), Class = Data.FindItem("rin")!.Id, Info = Data.FindItem("rin"), Quality = ItemQuality.Rare, IsIdentified = true, Location = ItemLocation.Inventory,
        Stats = new StatList([new Stat(StatId.MaxLife, life)]),
    };
}
