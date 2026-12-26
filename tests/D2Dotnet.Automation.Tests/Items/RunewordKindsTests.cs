using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// The kind of base a runeword is for (2026-12-14, run 2697: wanted in a Broad Sword, +298, Spirit was made in the first
/// 4-socket Claymore, +102, with their four Amns), and the runes a better one waits for.
/// </summary>
public sealed class RunewordKindsTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static readonly ItemId[] Spirit = [ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune];
    private static readonly ItemId[] Pledge = [ItemId.RalRune, ItemId.OrtRune, ItemId.TalRune];

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void A_Claymore_is_passed_over_for_Spirit_while_a_one_handed_sword_is_better_beside_a_shield(CharacterClass characterClass)
    {
        Item[] worn = [Plain("bwn", 1), Plain("tow", 2) with { Stats = new StatList([new Stat(StatId.FireResist, 20), new Stat(StatId.MaxLife, 30)]) }];
        var lines = new Lines();
        var planner = Planner(Character(characterClass, 85), Spirit, worn, lines);
        Assert.Null(planner.BestFor(Base("clm", 3)));
        Assert.Equal("Spirit", planner.BestFor(Base("bsd", 4))?.Runeword.Name);
        Assert.Contains(planner.Wanted(), p => p.Runeword.Name == "Spirit" && p.Base.Info!.IsTwoHanded == false && !p.ForMercenary);
        // On the ground it is left, and why is said as a player would.
        Assert.False(planner.IsWorthyBase(Base("clm", 5) with { Location = ItemLocation.Ground }));
        Assert.Contains(lines.Told, l => l.Contains("a Claymore takes both hands: waiting for a one-handed base for Spirit", StringComparison.Ordinal));
        // No empty hand to fill it with a shield: still the sword, for the one their runes make beside it.
        var staff = Planner(Character(characterClass, 85), [.. Spirit, .. Pledge], [Plain("sst", 1)], lines);
        Assert.Null(staff.BestFor(Base("clm", 3)));
        Assert.Contains(" beside a ", staff.BestFor(Base("bsd", 4))?.ToString() ?? "", StringComparison.Ordinal);
    }

    [GoldenFact]
    public void With_the_Claymores_Spirit_in_hand_the_one_handed_one_stays_wanted()
    {
        var made = Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == "Spirit"), RunewordPlanner.Planned(Data.FindItem("clm")!, 4), GemSlot.Weapon);
        var planner = Planner(Character(CharacterClass.Sorceress, 85), [.. Spirit, .. Pledge], [made with { Id = new UnitId(1), Location = ItemLocation.Equipped }]);
        var plan = planner.Wanted().FirstOrDefault(p => p.Runeword.Name == "Spirit");
        Assert.True(plan is { FreesHand: true, Base.Info.IsTwoHanded: false });
        Assert.Null(planner.BestFor(Base("clm", 3)));
    }

    [GoldenFact]
    public void A_Barbarian_holds_the_Claymore_in_one_hand_so_it_is_no_other_kind()
    {
        Item[] worn = [Plain("axe", 1), Plain("tow", 2)];
        Assert.Equal("Spirit", Planner(Character(CharacterClass.Barbarian, 120), Spirit, worn).BestFor(Base("clm", 3))?.Runeword.Name);
    }

    // (Steel, all of it for one who swings, was made for a level 18 Necromancer and worn for a wand with 16 mana, run3911 11:15:35, 23 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Sorceress)]
    public void Steel_is_not_made_for_one_who_casts(CharacterClass characterClass)
    {
        Item[] worn = [Plain("wnd", 1) with { Quality = ItemQuality.Magic, Stats = new StatList([new Stat(StatId.MaxMana, 16)]) }];
        Assert.Null(Planner(Character(characterClass, 85), [ItemId.TirRune, ItemId.ElRune], worn).BestFor(Base("mst", 3, 2)));
    }

    // (White in a wand, sixteen Countess runs for its Io, wanted while the last javelin was thrown and the hands empty; run4177 14:55:38, 26 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Amazon, false)]
    [InlineData(CharacterClass.Sorceress, true)]
    public void With_empty_hands_no_runeword_is_wanted_in_a_weapon_their_attack_is_not_cast_with(CharacterClass characterClass, bool wanted)
    {
        var character = Character(characterClass, 85) with
        {
            Skills = characterClass == CharacterClass.Amazon
                ? new Dictionary<SkillId, SkillPoints> { [SkillId.LightningFury] = new(10, 0, 0), [SkillId.ChargedStrike] = new(19, 0, 0) }.ToFrozenDictionary()
                : new Dictionary<SkillId, SkillPoints> { [SkillId.Blizzard] = new(20, 0, 0) }.ToFrozenDictionary(),
        };
        var planner = Planner(character, Spirit, []);
        Assert.Equal(wanted, planner.BestFor(Base("bsd", 4)) is not null);
        Assert.Equal(wanted, planner.Wanted().Any(p => !p.ForMercenary && p.Base.Info!.Type == "swor"));
    }

    [GoldenFact]
    public void Runes_a_better_runeword_waits_for_are_not_used_up()
    {
        // Their only Amn: Spirit's, not Strength's (Amn Tir) in an axe.
        ItemId[] runes = [.. Spirit, ItemId.TirRune];
        Item[] worn = [Plain("axe", 1)];
        var barbarian = Character(CharacterClass.Barbarian, 120);
        // (Enough of them for Spirit and for Edge, Tir Tal Amn, worth more to them too: then Strength is made.)
        var lines = new Lines();
        var spare = Planner(barbarian, [.. runes, ItemId.AmnRune, ItemId.AmnRune, ItemId.TirRune, ItemId.TalRune], worn, lines);
        Assert.Contains(spare.Wanted(), p => p.Runeword.Name == "Spirit");
        var made = spare.BestFor(Base("wax", 3, sockets: 2))?.Runeword.Name;
        Assert.True(made == "Strength", $"{made}; wanted {string.Join("; ", spare.Wanted())}; told {string.Join("; ", lines.Told)}");
        Assert.Null(Planner(barbarian, runes, worn).BestFor(Base("wax", 3, sockets: 2)));
    }

    // ---- Fixture ----

    private static MainPlayer Character(CharacterClass characterClass, int strength) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla",
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 65)]),
        BaseStats = new StatList([new Stat(StatId.Level, 65), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 60)]),
    };

    private static Item Plain(string code, uint id)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Equipped };
    }

    private static Item Base(string code, uint id, int sockets = 4) => RunewordPlanner.Planned(Data.FindItem(code)!, sockets) with
    {
        Id = new UnitId(id), IsSocketed = true, Location = ItemLocation.Inventory,
    };

    private static RunewordPlanner Planner(MainPlayer character, IReadOnlyList<ItemId> runes, IReadOnlyList<Item> worn, Lines? lines = null)
    {
        var game = new ItemsGame
        {
            Player = character,
            Inventory = new Inventory
            {
                Items = [.. runes.Select((r, n) => new Item { Id = new UnitId(1000 + (uint)n), Class = r, Info = Data.Items.Find(r), Quality = ItemQuality.Normal, Location = ItemLocation.Stash }), .. worn],
            },
        };
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        return new RunewordPlanner(game.Reader, Data, gear, new MemorySockets(), () => game.Player!, new EverLater(), lines)
        {
            Outfits = new OutfitPlanner(game.Reader, Data, gear, CharacterProfileProvider.Default, () => game.Player!, TimeProvider.System),
        };
    }

    private sealed class Lines : Microsoft.Extensions.Logging.ILogger<RunewordPlanner>
    {
        public List<string> Told { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Told.Add(formatter(state, exception));
    }
}
