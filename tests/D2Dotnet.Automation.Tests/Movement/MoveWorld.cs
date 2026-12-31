using System.Collections.Frozen;
using System.Text;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Movement;

/// <summary>
/// Them and what the movement, the navigation and the interaction ask of the world round them, in a test. Stage 69 of
/// .claude/rules/design.md (step 8): the ILegacyMovement seam is retired, and its fake (MovementTests' Legacy) became this:
/// the library's own roles over them where they need no game (the <see cref="HeartbeatPlayer"/>, the
/// <see cref="SkillMana"/> over a few skills' costs, the <see cref="SkillKeyBinder"/>, the <see cref="AreaArrivalGuard"/>,
/// the <see cref="MonsterQueries"/> and the <see cref="PanelCloser"/>), and fakes of the aim, their level's grid, the
/// survival check and the stall's watch, each noting its call in <see cref="Calls"/> as the seam's fake did.
/// </summary>
internal sealed class MoveWorld : IScreenAim, IPlayerGrid, IFieldUpkeep, IStallWatch
{
    // The skills' mana costs (manashift 8: the mana column is the cost): Teleport's is above each of the reserve's, and their
    // mana without the fight's reserve (MobilityManaReserve: Fire Ball and Meteor, the Sorceress's) is between a cast's
    // cost and the cost with the reserve.
    private static readonly (SkillId Skill, int Cost)[] Costs =
        [(SkillId.Teleport, 24), (SkillId.FireBall, 10), (SkillId.Meteor, 20), (SkillId.Leap, 9), (SkillId.BladeWarp, 12)];

    private static readonly GameDatabase SkillData = new(new SkillFiles());

    private readonly Lazy<HeartbeatPlayer> _heart;
    private readonly Lazy<SkillKeyBinder> _skillKeys;
    private readonly Lazy<AreaArrivalGuard> _arrival;
    private readonly Lazy<MonsterQueries> _monsters;
    private readonly Lazy<PanelCloser> _panels;

    public MoveWorld()
    {
        _heart = new(() =>
        {
            var state = new State(this);
            return new HeartbeatPlayer(state, new Heartbeat([], state));
        });
        _skillKeys = new(() => AttackRoles.Keys(KeyFailures));
        _arrival = new(() => new AreaArrivalGuard(new AutomationEventBus(), new FirstMoves(this)) { ArrivedAt = DateTime.UtcNow });
        _monsters = new(() => FakeGame.NoCombatQueries(Reader()));
        _panels = new(() => new PanelCloser(Reader(), new NoInput(), new FakeClock()));
        ManaRule = new SkillMana(SkillData, () => [new Needs(SkillId.Teleport), new Needs(SkillId.Leap), new Needs(SkillId.BladeWarp)],
            player => CharacterProfileProvider.Default.For(player.Class));
    }

    public List<string> Calls { get; } = [];

    public Point At { get; set; } = new(100, 100);

    /// <summary>Monsters beside those the world has of its own.</summary>
    public List<Monster> More { get; } = [];

    public AreaId Area { get; set; } = AreaId.BloodMoor;

    /// <summary>The mana for a cast with the fight's reserve kept.</summary>
    public bool Mana { get; set; } = true;

    /// <summary>The mana for a cast with the reserve spent too (fleeing).</summary>
    public bool ManaFleeing { get; set; } = true;

    public int Life { get; set; } = 100;

    /// <summary>Their skill points not yet spent.</summary>
    public int SkillPoints { get; set; }

    /// <summary>The waypoints the game's memory says the character has.</summary>
    public IReadOnlyList<AreaId> Waypoints { get; set; } = [];

    public bool Enemy { get; set; }

    /// <summary>Their mercenary's life in per cent, beside that Zombie and one more; none: no mercenary.</summary>
    public int? MercenaryLife { get; set; }

    /// <summary>How far off that Zombie stands.</summary>
    public int EnemyAway { get; set; } = 1;

    public Point Aimed { get; private set; }

    /// <summary>Their mode (1: standing still); none: the fake game's.</summary>
    public uint? Mode { get; set; }

    /// <summary>Their mode at each read, when it changes over time; before <see cref="Mode"/>.</summary>
    public Func<uint>? ModeNow { get; set; }

    /// <summary>The grid of their level (an open one by default).</summary>
    public MapGrid Grid { get; set; } = OpenGrid();

    // (Stage 46: their skills beyond the casts', for Leap's points; none: Teleport, Blade Warp, Fire Ball and Meteor alone.)
    public FrozenDictionary<SkillId, SkillPoints>? Skills { get; set; }

    /// <summary>Them, read afresh: the library's read through a heartbeat with no guard, over this.</summary>
    public HeartbeatPlayer Heart => _heart.Value;

    /// <summary>The mana rule over the skills' costs above (their mana set by <see cref="Mana"/> and <see cref="ManaFleeing"/>).</summary>
    public SkillMana ManaRule { get; }

    /// <summary>The skill keys bound anew when a key did not select its skill (<see cref="KeyFailures"/> counts the binds).</summary>
    public SkillKeyBinder SkillKeys => _skillKeys.Value;

    public KeyFailures KeyFailures { get; } = new();

    /// <summary>The first move after an arrival, logged once (noted as "first move ..." in <see cref="Calls"/>).</summary>
    public AreaArrivalGuard Arrival => _arrival.Value;

    /// <summary>The enemies near them: one Zombie beside them while <see cref="Enemy"/>.</summary>
    public MonsterQueries Monsters => _monsters.Value;

    /// <summary>
    /// The enemies near them as <see cref="Monsters"/> reads them, with a hurt check that answers <paramref name="hurts"/> for
    /// every monster (stage 69, step 11: the walk's threats and its oncoming errand read immune through the monster reads).
    /// </summary>
    public MonsterQueries Queries(bool hurts, GameDatabase? data = null) => Queries(new Hurts(hurts), data);

    /// <summary>
    /// The enemies near them as <see cref="Monsters"/> reads them, with <paramref name="hurt"/> as the hurt check (stage 69,
    /// step 13: the pick-up reads immune through the monster reads, the test setting what it answers).
    /// </summary>
    /// <param name="hurt">What is hurt.</param>
    /// <param name="data">The game's tables (each monster's pace); null: none.</param>
    public MonsterQueries Queries(IHurtCheck hurt, GameDatabase? data = null) =>
        new(Reader(), data ?? new GameDatabase(new NoFiles()), System.Reflection.DispatchProxy.Create<IActMap, FakeGame.NoCombat>(),
            new Lazy<IHurtCheck>(() => hurt));

    /// <summary>The panels closed (none is ever open here).</summary>
    public PanelCloser Panels => _panels.Value;

    /// <summary>The walker the walk mobility walks through (set by a test that walks through it).</summary>
    public Walker? Walker { get; set; }

    /// <summary>The walker through Lazy, as the walk mobility takes it.</summary>
    public Lazy<Walker> Walkers => new(() => Walker ?? throw new InvalidOperationException("No walker in this test."));

    /// <summary>The survival check through Lazy, as the walk mobility takes it.</summary>
    public Lazy<IFieldUpkeep> Upkeep => new(() => this);

    /// <summary>The states on the character (null: the fake game's own).</summary>
    public StateId[]? States { get; set; }

    public MainPlayer Player()
    {
        var mana = Mana ? 500 : ManaFleeing ? 25 : 0;
        var skills = new Dictionary<SkillId, SkillPoints>
        {
            [SkillId.Teleport] = new(1, 0, 0), [SkillId.BladeWarp] = new(1, 0, 0), [SkillId.FireBall] = new(1, 0, 0), [SkillId.Meteor] = new(1, 0, 0),
        };
        foreach (var (skill, points) in Skills ?? FrozenDictionary<SkillId, SkillPoints>.Empty)
            skills[skill] = points;
        var alive = FakeGame.Alive(Area, Life);
        if ((ModeNow?.Invoke() ?? Mode) is { } mode)
            alive = alive with { Mode = mode };
        return alive with
        {
            Position = At, RightSkill = SkillId.Teleport, Class = CharacterClass.Sorceress, Skills = skills.ToFrozenDictionary(),
            AvailableWaypoints = Waypoints, States = States ?? alive.States,
            Stats = new StatList([.. alive.Stats, new Stat(StatId.Mana, mana), .. SkillPoints > 0 ? new[] { new Stat(StatId.SkillPoints, SkillPoints) } : []]),
        };
    }

    public void StepTowardAim(int by)
    {
        var (dx, dy) = (Math.Sign(Aimed.X - At.X), Math.Sign(Aimed.Y - At.Y));
        At = new Point(At.X + dx * Math.Min(by, Math.Abs(Aimed.X - At.X)), At.Y + dy * Math.Min(by, Math.Abs(Aimed.Y - At.Y)));
    }

    // ---- The mobilities over this world ----

    public TeleportMobility Teleport(ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock, ILogger<TeleportMobility>? logger = null) =>
        new(Heart, ManaRule, SkillKeys, this, Arrival, caster, input, reader, clock, new CastTiming(), logger) { HoverNone = HoverNone, UnitHeld = UnitHeld };

    /// <summary>What the cursor is on, as the game reads it.</summary>
    public HoveredUnit? Hover { get; set; }

    /// <summary>Holds nothing as hovered (null: no targeter does), given to the teleports made from then on.</summary>
    public Func<IDisposable?>? HoverNone { get; set; }

    /// <summary>Whether an attack holds a unit as hovered, given to the teleports made from then on.</summary>
    public Func<bool>? UnitHeld { get; set; }

    /// <summary>How long the blade of a warp flies, given to the warps made from then on (null: no time).</summary>
    public Func<SkillId, double, TimeSpan>? BladeFlight { get; set; }

    public BladeWarpMobility BladeWarp(ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock, Func<SkillId, bool>? weaponCasts = null,
        ILogger<BladeWarpMobility>? logger = null, SkillCooldowns? casts = null, Func<Point, Point, bool>? wayOpen = null) =>
        // (Blade Warp's cooldown as skills.txt has it, localdelay 20 frames: no game files here; the golden test reads the table.)
        new(Heart, ManaRule, SkillKeys, this, Arrival, caster, input, reader, clock, new CastTiming(), weaponCasts, logger)
            { Cooldowns = s => s == SkillId.BladeWarp ? TimeSpan.FromMilliseconds(20 * 40) : TimeSpan.Zero, Casts = casts, WayOpen = wayOpen, FlightTime = BladeFlight };

    public LeapMobility Leap(ISkillCaster caster, IGameInput input, IGameClock clock, ILogger<LeapMobility>? logger = null) =>
        new(Heart, ManaRule, SkillKeys, this, Arrival, this, caster, input, clock, logger);

    public WalkMobility Walk(IGameInput input, Func<KeyBindings> keys, GameReader reader, IGameClock clock, IActivityReporter reporter,
        ILogger<WalkMobility>? logger = null) =>
        new(Heart, this, this, Monsters, Walkers, Upkeep, Arrival, this, Panels, input, keys, reader, clock, reporter, logger);

    public DefaultMovement Movement(IEnumerable<IMobility> mobilities) => new(Heart, mobilities) { Fled = Fled };

    /// <summary>Told of every teleport away from monsters.</summary>
    public Action? Fled { get; init; }

    public TeleportPlanner Planner(IClientArea window, IGameClock clock, ILogger<TeleportPlanner>? logger = null, Func<Point, Point, bool>? wayOpen = null) =>
        new(Heart, window, clock, new TeleportOptions(), logger) { WayOpen = wayOpen };

    // ---- IScreenAim ----

    public (int X, int Y) Aim(Point player, Point target, int aimHeight)
    {
        Aimed = target;
        if (Calls.Count == 0 || !Calls[^1].StartsWith("aim", StringComparison.Ordinal))
            Calls.Add($"aim {target.X},{target.Y}");
        return (target.X, target.Y);
    }

    public (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0)
    {
        Calls.Add($"screen {target.X},{target.Y}");
        return (target.X, target.Y);
    }

    public int AimHeightFor(Monster monster) => 0;

    // ---- IPlayerGrid ----

    public MapGrid GridHere() => Grid;

    public string StallFlags(Point from, Point to) => "0 0";

    // (Stage 69, step 9: the grid last made, as the threats on the way ask it.)
    public MapGrid? KnownGrid => Grid;

    // ---- IFieldUpkeep ----

    public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        if (!Calls.Contains("drink"))
            Calls.Add("drink");
        return Task.CompletedTask;
    }

    // ---- IStallWatch ----

    public Func<MainPlayer, string> Watch()
    {
        Calls.Add("watch input");
        return _ => "the input watched";
    }

    // An open level of 200 by 200 subtiles (40 by 40 tiles) at the world's origin.
    public static MapGrid OpenGrid() =>
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });

    // The reads of the monster queries and the panels: the enemy beside them, no panel open.
    private GameReader Reader() =>
        new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = new Reads(this) };

    private sealed class Reads(MoveWorld world) : IGameReadSource
    {
        private List<Monster> Monsters()
        {
            var all = new List<Monster>(world.More);
            if (!world.Enemy)
                return all;
            all.Add(Zombie(7, world.EnemyAway));
            if (world.MercenaryLife is not { } life)
                return all;
            all.Add(Zombie(8, world.EnemyAway + 1));
            all.Add(new Monster
            {
                Id = new UnitId(9), Class = MonsterId.Guard, Position = new Point(world.At.X + world.EnemyAway, world.At.Y + 1),
                Stats = new StatList([new Stat(StatId.Life, (Monster.FullLife * life + 99) / 100)]),
            });
            return all;
        }

        private Monster Zombie(uint id, int away) => new()
        {
            Id = new UnitId(id), Class = MonsterId.Zombie, Position = new Point(world.At.X + away, world.At.Y),
            Stats = new StatList([new Stat(StatId.Life, 100)]),
        };

        public T Read<T>(string read) => (T)(read switch
        {
            "Monsters" => (object)Monsters(),
            "Menus" => default(OpenMenus),
            _ => throw new InvalidOperationException($"No {read} in this world."),
        });
    }

    // The game state the heartbeat reads them from: them, as this world makes them.
    private sealed class State(MoveWorld world) : IGameState
    {
        public long Generation => 0;

        public GameSnapshot Snapshot => throw new NotSupportedException();

        public MainPlayer Player => world.Player();

        public IReadOnlyList<Monster> Monsters => [];

        public Inventory Inventory => throw new NotSupportedException();

        public IReadOnlyList<GameObject> Objects => [];

        public IReadOnlyDictionary<QuestId, QuestStatus> Quests => throw new NotSupportedException();

        public OpenMenus Menus => default;

        public void Invalidate()
        {
        }
    }

    // The arrival guard's first-move line, noted as the seam's fake noted it ("first move teleporting").
    private sealed class FirstMoves(MoveWorld world) : ILogger<AreaArrivalGuard>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // "Moving (walking) 0.3 s after arriving in BloodMoor."
            var line = formatter(state, exception);
            var how = line.Split('(', ')')[1];
            world.Calls.Add($"first move {how}");
        }
    }

    // A way of moving that casts a skill, for the mana rule's reserve (the fight's mana kept for a skill one casts).
    private sealed class Needs(SkillId skill) : IMobility
    {
        public MobilityKind Kind => MobilityKind.Blink;

        public IReadOnlyList<SkillId> RequiredSkills => [skill];

        public bool CanCrossHiddenWalls => false;

        public bool CanUse(MoveContext context) => false;

        public bool Has(MainPlayer player) => false;

        public double Score(MoveContext context, Point to) => 0;

        public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    // A hurt check with one answer for every monster.
    private sealed class Hurts(bool hurts) : IHurtCheck
    {
        public bool CanHurt(MainPlayer player, Monster monster) => hurts;
    }

    // skills.txt with the costs above.
    private sealed class SkillFiles : IGameFileProvider
    {
        private static readonly byte[] Skills = Encoding.ASCII.GetBytes(
            "*Id\tskill\tmana\tmanashift\n" + string.Concat(Costs.Select(c => $"{(int)c.Skill}\t{c.Skill}\t{c.Cost}\t8\n")));

        public bool Exists(string path) => path == GameDatabase.ExcelDirectory + "skills.txt";

        public byte[]? ReadFile(string path) => Exists(path) ? Skills : null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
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

    private sealed class NoInput : IGameInput
    {
        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
        }

        public void RightClick()
        {
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void PressKey(int virtualKey)
        {
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }
}
