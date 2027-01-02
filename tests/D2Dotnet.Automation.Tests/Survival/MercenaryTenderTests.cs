using System.Reflection;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// Stage 69 (step 5) of the architecture's migration: the mercenary's potions, the FieldUpkeep's part moved from the SampleBot's
/// Bot.TendMercenary. Below half their life a potion from their belt (Shift and the belt key); when their life then reads
/// just as before (a reading stuck at 24% in town once took four rejuvenations), no more potions for them for two minutes.
/// </summary>
public sealed class MercenaryTenderTests
{
    private const int BeltKey = 0x31;

    [Fact]
    public void A_reading_that_stands_still_after_a_potion_pauses_their_potions_for_two_minutes()
    {
        var f = new Fixture();
        f.Mercenary(life: 80);
        f.Tend();
        Assert.Empty(f.Input.Keys);

        // Below half: a healing potion from belt column 1, Shift held.
        f.Mercenary(life: 20);
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);
        Assert.Contains("The mercenary's life is 20%: gave them a SuperHealingPotion from belt column 1.", f.Lines);

        // 2 s on, too soon to judge; 5 s on, no monster near them, their life still reads 20%: not trusted, none for two minutes.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
        f.Tend();
        Assert.DoesNotContain(f.Lines, l => l.Contains("still reads", StringComparison.Ordinal));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);
        Assert.Contains("The mercenary's life still reads 20% after a potion: no more potions for them for two minutes.", f.Lines);

        // Still within the two minutes.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(97));
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);

        // The two minutes over: a potion again.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(25));
        f.Tend();
        Assert.Equal([BeltKey, BeltKey], f.Input.Keys);
        Assert.False(f.State.MercenaryDead);
    }

    [Fact]
    public void Their_life_moving_again_ends_the_pause()
    {
        var f = new Fixture();
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 20);
        f.Tend();
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        f.Tend();
        Assert.Contains("The mercenary's life still reads 20% after a potion: no more potions for them for two minutes.", f.Lines);

        // Ten seconds on they are struck: the reading is no dead one, and they get a potion.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(10));
        f.Mercenary(life: 15);
        f.Tend();
        Assert.Equal([BeltKey, BeltKey], f.Input.Keys);
    }

    [Fact]
    public void A_potion_that_raises_their_life_is_followed_by_the_next_after_two_and_a_half_seconds()
    {
        var f = new Fixture();
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 20);
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);

        // It took (22%), but not 2.5 s since the last.
        f.Mercenary(life: 22);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);
        Assert.DoesNotContain(f.Lines, l => l.Contains("still reads", StringComparison.Ordinal));

        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        f.Tend();
        Assert.Equal([BeltKey, BeltKey], f.Input.Keys);
    }

    [Fact]
    public void Hit_for_more_than_the_potion_gave_they_get_the_next_one()
    {
        // (Six: more than the half of the belt that stays for the character.)
        var f = new Fixture { Healings = 6 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 47);
        f.Tend();
        Assert.Equal([BeltKey], f.Input.Keys);

        f.Mercenary(life: 15);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        f.Tend();
        Assert.Equal([BeltKey, BeltKey], f.Input.Keys);
        Assert.DoesNotContain(f.Lines, l => l.Contains("still reads", StringComparison.Ordinal));
    }

    [Fact]
    public void A_reading_never_seen_at_half_or_more_gets_no_potion()
    {
        // (A new one read 24% in town, never changing, and was given four rejuvenations.)
        var f = new Fixture();
        f.Mercenary(life: 24);
        f.Tend();
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(10));
        f.Tend();
        Assert.Empty(f.Input.Keys);
    }

    /// <summary>Run 2691: 26% of their life among fifteen Doom Knights, a healing potion of 2% a second, dead 1.7 s later.</summary>
    [Fact]
    public void In_a_pack_they_get_what_heals_at_once_from_half_their_life_down()
    {
        var f = new Fixture { Healings = 1, Rejuvenations = 3 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Pack(5);
        f.Mercenary(life: 45);
        f.Tend();
        Assert.Contains(f.Lines, l => l.Contains("45%: gave them a RejuvenationPotion", StringComparison.Ordinal));
    }

    /// <summary>The first try of the Chaos Sanctuary: they were given 2 healing and 3 rejuvenations in three minutes, and their healing ran out.</summary>
    [Fact]
    public void Two_healing_and_two_rejuvenations_stay_theirs_while_their_own_life_is_in_question()
    {
        var f = new Fixture { Healings = 2, Rejuvenations = 2, OwnLife = 50 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Pack(5);
        f.Mercenary(life: 20);
        f.Tend();
        Assert.Empty(f.Input.Keys);
    }

    /// <summary>Run2777, 09:05: they lay at 14% to 6% among Doom Knights and Venom Lords for 3.3 s, their life 73%, and got nothing.</summary>
    [Fact]
    public void Below_a_quarter_with_their_life_safe_they_get_their_second_last_rejuvenation()
    {
        var f = new Fixture { Healings = 2, Rejuvenations = 2, OwnLife = 73 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Pack(6);
        f.Mercenary(life: 14);
        f.Tend();
        Assert.Contains(f.Lines, l => l.Contains("14%: gave them a RejuvenationPotion", StringComparison.Ordinal));
    }

    /// <summary>Run4319, 06:27:35: three of four full ones in 16 seconds, and the character with none five minutes later.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void The_second_last_rejuvenation_stays_for_a_character_who_needed_them_lately(int rejuvenations, int given)
    {
        var f = new Fixture { Healings = 0, Rejuvenations = rejuvenations, OwnLife = 100, Reserve = D2Dotnet.Automation.Town.ProfileRestockPlan.Rejuvenations + 1 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 16);
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run3984, 09:01:30: one healing potion left in the belt and nine in the bag, the character at 89% life, and they got nothing.</summary>
    [Theory]
    [InlineData(1, 9, 89, 1)]
    [InlineData(1, 0, 89, 0)] // the last one there is
    [InlineData(1, 9, 40, 0)] // the character's own life in question
    [InlineData(2, 9, 40, 1)]
    public void Healing_potions_in_the_bag_count_for_what_stays_in_the_belt(int belt, int bag, int own, int given)
    {
        var f = new Fixture { Healings = belt, Bag = bag, OwnLife = own };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 35);
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run3986, 09:41:54: one of two healing potions refused at 47% life, and a rejuvenation given at 18% four seconds later.</summary>
    [Theory]
    [InlineData(2, 2, 83, 1)]
    [InlineData(1, 2, 83, 0)]
    [InlineData(2, 2, 40, 0)] // the character's own life in question
    public void A_rejuvenation_stands_in_for_one_of_the_healing_potions_kept(int healing, int rejuvenations, int own, int given)
    {
        var f = new Fixture { Healings = healing, Rejuvenations = rejuvenations, OwnLife = own };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 47);
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run4214, 03:29:25: six of the belt's eight given within half a minute, the first at 71%, and none left for the character.</summary>
    [Theory]
    [InlineData(8, 0, 71, 1)]
    [InlineData(4, 0, 71, 0)] // half of the belt's stay while the mercenary can wait
    [InlineData(4, 4, 71, 1)] // the bag refills them
    [InlineData(4, 0, 46, 1)] // and not once their life is in question
    public void Above_half_their_life_half_of_the_belt_s_potions_stay_for_the_character(int belt, int bag, int life, int given)
    {
        var f = new Fixture { Healings = belt, Bag = bag, OwnLife = 90 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: life);
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run4272, 18:58:55: the belt's last two given at 67 and 31%, and the character left the Ancients with none two seconds later.</summary>
    [Theory]
    [InlineData(4, 4, 31, 90, 0)]
    [InlineData(5, 4, 31, 90, 1)] // more than the half
    [InlineData(4, 4, 20, 90, 1)] // the mercenary about to fall, the character well
    [InlineData(4, 4, 20, 50, 0)]
    [InlineData(4, 8, 35, 100, 1)] // the bag refills it, and as much again
    [InlineData(4, 8, 35, 50, 0)] // the character's own life in question
    [InlineData(4, 8, 60, 100, 0)] // the mercenary can wait
    public void Half_of_the_belt_stays_for_a_character_who_needed_rejuvenations_lately_unless_the_bag_holds_plenty(int belt, int bag, int life, int own, int given)
    {
        var f = new Fixture { Healings = belt, Bag = bag, OwnLife = own, Reserve = D2Dotnet.Automation.Town.ProfileRestockPlan.Rejuvenations + 1 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: life);
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run4215, 03:45:16: seven potions in 17 seconds, their life falling all the same.</summary>
    [Theory]
    [InlineData(30, 1)] // lower than at the last potion: it does not keep up
    [InlineData(48, 2)] // higher: it does
    public void A_potion_that_does_not_keep_up_is_followed_by_none_of_the_character_s_half(int then, int given)
    {
        var f = new Fixture { Healings = 4, OwnLife = 90 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Mercenary(life: 40);
        f.Tend();
        Assert.Single(f.Input.Keys);
        f.Mercenary(life: then);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        f.Tend();
        Assert.Equal(given, f.Input.Keys.Count);
    }

    /// <summary>Run2777, 09:11: 72% still read 1.5 s after a potion among Doom Knights paused their potions; dead 55 s later.</summary>
    [Fact]
    public void A_reading_held_by_a_potion_among_monsters_does_not_pause_their_potions()
    {
        var f = new Fixture { Healings = 6 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Pack(5);
        f.Mercenary(life: 72);
        f.Tend();
        Assert.Single(f.Input.Keys);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        f.Tend();
        Assert.DoesNotContain(f.Lines, l => l.Contains("still reads", StringComparison.Ordinal));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        f.Tend();
        Assert.Equal(2, f.Input.Keys.Count);
    }

    [Fact]
    public void Their_last_rejuvenation_stays_theirs_while_the_character_is_hurt()
    {
        var f = new Fixture { Rejuvenations = 1, OwnLife = 60 };
        f.Mercenary(life: 80);
        f.Tend();
        f.Pack(5);
        f.Mercenary(life: 20);
        f.Tend();
        Assert.Contains(f.Lines, l => l.Contains("20%: gave them a SuperHealingPotion", StringComparison.Ordinal));
    }

    [Fact]
    public void Hurt_they_get_a_healing_potion_while_it_can_still_tell_and_the_next_when_it_has_worked()
    {
        var f = new Fixture { Healings = 6 };
        f.Mercenary(life: 70);
        f.Tend();
        Assert.Single(f.Input.Keys);
        f.Mercenary(life: 68);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(4));
        f.Tend();
        Assert.Single(f.Input.Keys);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(4));
        f.Tend();
        Assert.Equal(2, f.Input.Keys.Count);
    }

    [Fact]
    public void Their_death_is_told_with_their_last_readings_and_the_last_potion()
    {
        var f = new Fixture();
        foreach (var life in new[] { 80, 45, 20 })
        {
            f.Mercenary(life);
            f.Tend();
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        }

        f.Mercenary(life: 0);
        f.Tend();
        Assert.Contains("their life 80% 3.0 s, 45% 2.0 s, 20% 1.0 s before; round them no monster; their last potion 2.0 s before.", Assert.Single(f.Lines, l => l.Contains("died", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    private sealed class Fixture : IGameReadSource
    {
        private readonly MercenaryTender _tender;
        private readonly List<Monster> _monsters = [];
        private readonly IRestockPlan _plan = DispatchProxy.Create<IRestockPlan, NoSurplus>();

        /// <summary>The rejuvenations kept for the character, more than their base once they drank some lately.</summary>
        public int Reserve { init => ((NoSurplus)(object)_plan).Reserve = value; }

        public Fixture()
        {
            var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };
            var keys = new KeyBindings { UseBelt = [.. Enumerable.Range(0, KeyBindings.BeltSlots).Select(c => new KeyBinding(new Key((byte)(BeltKey + c), 0), default))] };
            var monsters = FakeGame.NoCombatQueries(reader);
            _tender = new MercenaryTender(reader, Input, () => keys, Clock, State, monsters, Proofs.Add, _plan, new LineLogger(Lines));
        }

        public FakeClock Clock { get; } = new();

        public KeptInput Input { get; } = new();

        public MercenaryState State { get; } = new();

        public List<string> Proofs { get; } = [];

        public List<string> Lines { get; } = [];

        public int OwnLife { get; init; } = 100;

        public int Healings { get; init; } = 3;

        public int Rejuvenations { get; init; }

        public int Bag { get; init; }

        private MainPlayer Character => new()
        {
            Area = AreaId.BloodMoor, IsMainPlayer = true, Name = "Ayla", Position = new Point(100, 100),
            Stats = new StatList([new Stat(StatId.Life, OwnLife), new Stat(StatId.MaxLife, 100)]),
        };

        // Three healing potions in their belt (one more than are kept for them), or as a test has it.
        private Inventory Inventory => new()
        {
            Items = [.. Enumerable.Range(0, Bag).Select(n => Potion(100 + n, ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion) with { Location = ItemLocation.Inventory })],
            Belt = new Belt
            {
                Items = [.. Enumerable.Range(0, Healings + Rejuvenations).Select(n => n < Healings
                    ? Potion(n, ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion) : Potion(n, ItemId.RejuvenationPotion, "rpot"))],
            },
        };

        private static Item Potion(int column, ItemId kind, string type) => new()
        {
            Id = new UnitId(2000 + (uint)column), Class = kind, Location = ItemLocation.Belt, Position = new Point(column, 0),
            Info = new ItemInfo(kind, ItemKind.Misc, kind.ToString(), "", "", "", "", "", type, 1, 1, 0, 0),
        };

        /// <summary>Doom Knights round them (kept while their life changes).</summary>
        public void Pack(int count) => _pack = [.. Enumerable.Range(0, count).Select(n => new Monster
        {
            Id = new UnitId(100 + (uint)n), Class = MonsterId.DoomKnight, Position = new Point(103, 98 + n), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        })];

        private List<Monster> _pack = [];

        public void Mercenary(int life)
        {
            _monsters.Clear();
            _monsters.AddRange(_pack);
            _monsters.Add(new Monster
            {
                Id = new UnitId(7), Class = MonsterId.Guard, Position = new Point(102, 100),
                Stats = new StatList([new Stat(StatId.Life, (Monster.FullLife * life + 99) / 100)]),
            });
        }

        public void Tend() => _tender.TendMercenary(Character);

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => Character,
            "Monsters" => (object)_monsters.ToList(),
            "Corpses" => new List<Monster>(),
            "Inventory" => Inventory,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    /// <summary>A restock plan with no surplus of anything in the belt.</summary>
    public class NoSurplus : DispatchProxy
    {
        /// <summary>What the plan keeps of rejuvenations.</summary>
        public int Reserve { get; set; } = D2Dotnet.Automation.Town.ProfileRestockPlan.Rejuvenations;

        /// <inheritdoc/>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "Surplus" ? null
                : targetMethod?.Name == "BeltLayout" ? new[] { PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana } : targetMethod?.Name == "get_Rejuvenations" ? Reserve : throw new InvalidOperationException($"{targetMethod?.Name} was asked of a role these tests do not give.");
    }

    private sealed class LineLogger(List<string> lines) : ILogger<MercenaryTender>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add(formatter(state, exception));
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
