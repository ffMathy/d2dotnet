using System.Globalization;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Xunit;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>What a pack was said to take beside what it took: every fall of their life counted, whatever came back meanwhile.</summary>
public class PackLedgerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 14, 22, 0, 0, TimeSpan.Zero);

    private readonly Lines _lines = new();
    private PackLedger _ledger;
    private DateTimeOffset _now = Start;

    public PackLedgerTests() => _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines);

    [Fact]
    public void Each_fall_of_their_life_counts_and_what_a_potion_gives_back_is_not_taken_off()
    {
        Beat(1000, Monsters(3, striking: 1));
        Beat(800, Monsters(3, striking: 1));
        Beat(950, Monsters(3, striking: 1));
        Beat(700, Monsters(2, striking: 1));
        Beat(698, Monsters(1, striking: 0));
        for (var i = 0; i < 20; i++)
            Beat(698, []);

        var line = Assert.Single(_lines.Logged);
        Assert.Contains("over: met 3, killed 3, most near 3, still near 0", line, StringComparison.Ordinal);
        Assert.Contains("Said: 500 life (50%)", line, StringComparison.Ordinal);
        Assert.Contains("Was: 452 life (45% of 1000)", line, StringComparison.Ordinal);
        Assert.Contains("blows 2, hardest 250, trickled 2, from 1000 to lowest 698", line, StringComparison.Ordinal);
        Assert.Contains("by who struck: Zombie 452;", line, StringComparison.Ordinal);
        // Three near, one of them striking, for most of the fight: a third of the time near is striking.
        var kind = System.Text.RegularExpressions.Regex.Match(line, @"by kind, seconds near and striking: Zombie (\d+\.\d)/(\d+\.\d)\.$");
        Assert.True(kind.Success, line);
        Assert.InRange(double.Parse(kind.Groups[2].Value, CultureInfo.InvariantCulture) / double.Parse(kind.Groups[1].Value, CultureInfo.InvariantCulture), 0.25, 0.45);
    }

    // (The Oak Sage dies: all of their life falls, the share stays, and nobody struck; run4340 11:57:17, 28 December 2026.)
    [Fact]
    public void Life_that_goes_as_all_of_it_shrinks_is_no_blow()
    {
        Beat(1500, Monsters(3, striking: 1), all: 1500);
        Beat(1000, Monsters(3, striking: 1), all: 1000);
        Beat(900, Monsters(3, striking: 1), all: 1000);
        for (var i = 0; i < 20; i++)
            Beat(900, []);

        Assert.Contains("Was: 100 life", Assert.Single(_lines.Logged), StringComparison.Ordinal);
    }

    // (The Grand Vizier of Chaos, killed by the stream sent at a guard; run3872, 22 December 2026.)
    [Fact]
    public void A_super_unique_that_falls_near_them_is_told_once_and_one_left_behind_is_not()
    {
        var fell = new List<int>();
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines) { SuperUniqueFell = fell.Add };
        List<Monster> With(int row) => [.. Monsters(2, striking: 0), Monsters(1, striking: 0)[0] with { Id = new UnitId(90), Type = MonsterType.SuperUnique, SuperUniqueId = row }];
        Beat(1000, With(38));
        Assert.Empty(fell);
        Beat(1000, Monsters(2, striking: 0));
        Beat(1000, Monsters(2, striking: 0));
        Assert.Equal([38], fell);
        Beat(1000, With(37));
        Beat(1000, [], x: 300); // (walked away from)
        Assert.Equal([38], fell);
    }

    [Theory]
    [InlineData(100, false)] // turned to stone again
    [InlineData(20, true)]
    public void A_super_unique_gone_with_most_of_their_life_has_not_fallen(int percent, bool falls)
    {
        var fell = new List<int>();
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines) { SuperUniqueFell = fell.Add };
        var korlic = Monsters(1, striking: 0)[0] with
        {
            Id = new UnitId(90), Type = MonsterType.SuperUnique, SuperUniqueId = 45,
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * percent / 100), new Stat(StatId.MaxLife, Monster.FullLife)]),
        };
        Beat(1000, [korlic]);
        Beat(1000, []);
        Assert.Equal(falls, fell.Count == 1);
    }

    // (Lord De Seis behind their Doom Knights as an Abyss went at one of those; run4164 12:06:18, 26 December 2026.)
    [Fact]
    public void A_super_unique_that_falls_beyond_the_pack_is_told_by_their_body()
    {
        var fell = new List<int>();
        IReadOnlyList<Monster> dead = [];
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines) { SuperUniqueFell = fell.Add, Dead = () => dead };
        var far = Monsters(1, striking: 0)[0] with { Id = new UnitId(90), Type = MonsterType.SuperUnique, SuperUniqueId = 37, Position = new Point(130, 100) };
        Beat(1000, [.. Monsters(2, striking: 0), far]);
        Beat(1000, Monsters(2, striking: 0)); // (out of sight, no body)
        Assert.Empty(fell);
        Beat(1000, [.. Monsters(2, striking: 0), far]);
        dead = [far with { Mode = 12 }];
        Beat(1000, Monsters(2, striking: 0));
        Assert.Equal([37], fell);
    }

    [Fact]
    public void The_blow_that_kills_them_belongs_to_the_pack_and_is_told_once()
    {
        Beat(1000, Monsters(8, striking: 8));
        Beat(0, Monsters(8, striking: 8));
        Beat(0, Monsters(8, striking: 8));
        var line = Assert.Single(_lines.Logged);
        Assert.Contains("the character died", line, StringComparison.Ordinal);
        Assert.Contains("Was: 1000 life", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fall_with_nobody_striking_is_laid_to_nobody_and_a_jump_is_a_hop()
    {
        Beat(1000, Monsters(1, striking: 0));
        Beat(900, Monsters(1, striking: 0), x: 110);
        Beat(900, [], x: 110, area: AreaId.ColdPlains);
        var line = Assert.Single(_lines.Logged);
        Assert.Contains("nobody seen striking 100", line, StringComparison.Ordinal);
        Assert.Contains("hops 1,", line, StringComparison.Ordinal);
    }

    [Fact]
    public void When_others_alone_are_near_it_is_another_pack()
    {
        Beat(1000, Monsters(3, striking: 1));
        Beat(900, [Monsters(1, striking: 0)[0], Other(50)]);
        Beat(850, [Other(50), Other(51)]);
        Beat(800, [Other(50), Other(51)]);
        for (var i = 0; i < 20; i++)
            Beat(800, []);
        Assert.Equal(2, _lines.Logged.Count);
        Assert.Contains("others came: met 4, killed 3, most near 3", _lines.Logged[0], StringComparison.Ordinal);
        Assert.Contains("Was: 150 life", _lines.Logged[0], StringComparison.Ordinal);
        Assert.Contains("met 2, killed 2, most near 2", _lines.Logged[1], StringComparison.Ordinal);
        Assert.Contains("Was: 50 life", _lines.Logged[1], StringComparison.Ordinal);

        static Monster Other(uint id) => Monsters(1, striking: 0)[0] with { Id = new UnitId(id) };
    }

    [Fact]
    public void Each_kind_is_held_to_what_it_took_and_a_blow_nobody_was_seen_striking_is_shared_as_what_was_said()
    {
        var kinds = new List<(MonsterId, double, double)>();
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says(new() { [MonsterId.Zombie] = 0.4, [MonsterId.BoneMage4] = 0.6 })), _lines) { FoughtKind = (kind, said, took) => kinds.Add((kind, said, took)) };
        // The mage strikes for 300, then 300 more with nobody seen striking.
        Beat(1000, Both(mage: 4));
        Beat(700, Both(mage: 4));
        for (var i = 0; i < 12; i++)
            Beat(700, Both(mage: 1));
        Beat(400, Both(mage: 1));
        Beat(400, [], area: AreaId.ColdPlains);
        Assert.Equal([(MonsterId.Zombie, 200.0, 120.0), (MonsterId.BoneMage4, 300.0, 480.0)], kinds.Select(k => (k.Item1, Math.Round(k.Item2, 3), Math.Round(k.Item3, 3))).OrderBy(k => k.Item2));

        static List<Monster> Both(uint mage) => [Monsters(1, striking: 0)[0], Monsters(1, striking: 0)[0] with { Id = new UnitId(9), Class = MonsterId.BoneMage4, Mode = mage }];
    }

    // (The Ancients' blows are 4 to 7 by the tables, and took 247 of 1,037; run4257 14:00:28, 27 December 2026.)
    [Theory]
    [InlineData(4, 1, 100, true)]
    [InlineData(4, 1, 90, false)] // no hard blow
    [InlineData(4, 4, 300, false)] // whose of the two it was is not told
    [InlineData(1, 1, 300, false)] // nobody seen striking
    public void A_kind_that_alone_struck_as_much_life_fell_at_once_hits_hard(uint mage, uint zombie, int fell, bool hard)
    {
        var told = new List<MonsterId>();
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines) { HitHard = told.Add };
        List<Monster> near = [Monsters(1, striking: 0)[0] with { Mode = zombie }, Monsters(1, striking: 0)[0] with { Id = new UnitId(9), Class = MonsterId.BoneMage4, Mode = mage }];
        Beat(1000, near);
        Beat(1000 - fell, near);
        Assert.Equal(hard ? [MonsterId.BoneMage4] : [], told);
    }

    [Fact]
    public void A_fight_broken_off_holds_the_assessment_to_it_only_when_it_took_more_than_was_said()
    {
        var fought = new List<(AreaId, double, double)>();
        _ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines) { Fought = (area, said, took) => fought.Add((area, said, took)) };
        void Pack(int life)
        {
            Beat(1000, Monsters(3, striking: 1));
            Beat(life, Monsters(2, striking: 1));
        }

        // Left for another level at once: a part of what was said, then more.
        Pack(900);
        Beat(900, [], area: AreaId.ColdPlains);
        Assert.Empty(fought);
        Pack(400);
        Beat(400, [], area: AreaId.ColdPlains);
        Assert.Equal((AreaId.BloodMoor, 500.0, 600.0), Assert.Single(fought));

        // Fought out.
        Pack(900);
        for (var i = 0; i < 20; i++)
            Beat(900, []);
        Assert.Equal((AreaId.BloodMoor, 500.0, 100.0), fought[^1]);
        Assert.Equal(2, fought.Count);

        // The character died of it, and killed none.
        Beat(1000, Monsters(3, striking: 1));
        Beat(0, Monsters(3, striking: 1));
        Assert.Equal((AreaId.BloodMoor, 500.0, 1000.0), fought[^1]);

        // Broken off after half the time it was said to last (10 s), some of them dead: it tells too.
        var count = fought.Count;
        Beat(1000, Monsters(3, striking: 1));
        for (var i = 0; i < 70; i++)
            Beat(1000, Monsters(i < 60 ? 3 : 2, striking: 1));
        Beat(1000, [], area: AreaId.ColdPlains);
        Assert.Equal((AreaId.BloodMoor, 500.0, 0.0), fought[^1]);
        Assert.Equal(count + 1, fought.Count);
    }

    [Fact]
    public void Those_the_character_left_behind_are_not_killed()
    {
        Beat(1000, Monsters(4, striking: 0));
        Beat(1000, [], x: 160);
        for (var i = 0; i < 20; i++)
            Beat(1000, [], x: 160);
        Assert.Contains("met 4, killed 0,", Assert.Single(_lines.Logged), StringComparison.Ordinal);
    }

    [Fact]
    public void In_town_and_with_nobody_near_there_is_nothing_to_tell()
    {
        Beat(1000, Monsters(5, striking: 5), area: AreaId.RogueEncampment);
        Beat(500, [], area: AreaId.BloodMoor);
        Beat(100, [], area: AreaId.BloodMoor);
        Assert.Empty(_lines.Logged);
    }

    [Fact]
    public void What_a_fight_was_said_of_is_told_with_it_so_that_it_can_be_asked_again()
    {
        Beat(1000, Monsters(2, striking: 1));
        Beat(900, []);
        for (var i = 0; i < 20; i++)
            Beat(900, []);
        // (Each with less than a hundredth of its life, and alive: 1 %.)
        Assert.Equal("Pack made of: Zombie/Normal//3,0/1/4/0 Zombie/Normal//3,0/1/1/0", _lines.All[^1]);
        Assert.Contains("MaxLife=1000", Assert.Single(_lines.All, l => l.StartsWith("Pack met by", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    // (Durance of Hate, 14 December 2026, 23:57:49: a doll burst beside them, and no shot of theirs in the log.)
    [Fact]
    public void Who_was_about_one_that_blew_up_beside_them_is_told()
    {
        Monster doll = Monsters(1, striking: 0)[0], mercenary = doll with { Id = new UnitId(9), Class = MonsterId.Guard, Position = new Point(105, 100), Mode = 4 };
        var ledger = new PackLedger(new Lazy<IThreatAssessment>(new Says()), _lines)
        {
            Bursting = (() => [new Missile { Name = "fireball", Position = new Point(104, 100) }, new Missile { Name = "firebolt", Position = new Point(140, 100) }], m => m.Class == MonsterId.Zombie),
        };
        void Look(int life, params Monster[] all) =>
            ledger.Note(_now += TimeSpan.FromMilliseconds(100), new MainPlayer { Area = AreaId.BloodMoor, Position = new Point(100, 100), Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 1000)]) }, () => all);
        Look(1000, doll, mercenary);
        Look(830, mercenary);
        Assert.Equal("Blown up beside them, 170 of their life: Zombie 3 off, about it the mercenary 2 from it, striking, fireball 1 from it.", Assert.Single(_lines.All, l => l.StartsWith("Blown", StringComparison.Ordinal)));
        Look(600, mercenary);
        Assert.Single(_lines.All, l => l.StartsWith("Blown", StringComparison.Ordinal));
    }

    private void Beat(int life, IReadOnlyList<Monster> monsters, int x = 100, AreaId area = AreaId.BloodMoor, int all = 1000)
    {
        _now += TimeSpan.FromMilliseconds(100);
        _ledger.Note(_now, new MainPlayer { Area = area, Position = new Point(x, 100), Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, all)]) }, () => monsters);
    }

    private static Monster[] Monsters(int count, int striking) =>
        [.. Enumerable.Range(0, count).Select(i => new Monster
        {
            Id = new UnitId((uint)i + 1), Class = MonsterId.Zombie, Position = new Point(103, 100), Mode = i < striking ? 4u : 1u, Stats = new StatList([new Stat(StatId.Life, 100)]),
        })];

    private sealed class Says(Dictionary<MonsterId, double>? byKind = null) : IThreatAssessment
    {
        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => new(ThreatGrade.Danger, 0.5, 50, 10, "a pack") { ByKind = byKind ?? [] };

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(ThreatReport.None, ThreatReport.None);
    }

    private sealed class Lines : ILogger<PackLedger>
    {
        public List<string> All { get; } = [];

        public List<string> Logged => [.. All.Where(l => l.StartsWith("Pack measured", StringComparison.Ordinal))];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add(formatter(state, exception));
    }
}
