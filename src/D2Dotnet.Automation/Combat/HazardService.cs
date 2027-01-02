using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: the fire on the ground and the lightning (Bot.Fight.cs: OwnFire, _fireSeen,
// GroundFire, FromRay, InFire, StepOutOfFire, _lastLightningDodge, DodgeLightning), moved verbatim with their comments.
// The way out is the movement's Escape (stage 29), the step the reporter's, the times the clock's (the system's in the
// bot, so the same as DateTime.UtcNow). The bot's members forwarded here until stage 69. Stage 41: their own fire (OwnFire, and the class
// check that it is a sorceress's) is their profile's OwnGroundFire, the same names, matched ignoring case as before.
// Stage 62: StepOutOfFireAsync and DodgeLightningAsync, the escape awaited, a token passed down.

/// <summary>The combat's log lines, as the SampleBot logged them.</summary>
internal static partial class CombatLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    public static partial void Line(ILogger logger, string line);
}

/// <summary>The hazards near them: fire on the ground stepped out of, lightning dodged, beams (rays) kept off.</summary>
public sealed partial class HazardService
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly HazardReader _hazards;
    private readonly HazardPrice _price;
    private readonly ICharacterProfileProvider _profiles;

    private readonly HashSet<string> _fireSeen = [];

    private DateTime _lastLightningDodge = DateTime.MinValue;

    // Within this of the last dodge, another only with their life below AgainBelowLife percent.
    private static readonly TimeSpan AgainWithin = TimeSpan.FromSeconds(2.5);
    private const int AgainBelowLife = 60;

    /// <summary>Hazards read through <paramref name="reader"/>, stepped out of through <paramref name="movement"/>.</summary>
    /// <param name="reader">The missiles near them.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="movement">The way out (Escape: teleported when the character can, else walked).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The lightning dodge's pace.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their profile, whose own fire on the ground does not hurt them (the built-in ones without).</param>
    public HazardService(GameReader reader, HeartbeatPlayer player, IPlayerGrid grid, IMovement movement, IActivityReporter reporter, IGameClock clock,
        ILogger<HazardService>? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _player, _grid, _movement, _reporter, _time) = (reader, player, grid, movement, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _price = new HazardPrice(() => Difficulty?.Invoke() ?? D2Dotnet.Difficulty.Normal);
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _hazards = new HazardReader(reader, _profiles, () => Monsters, _price);
    }

    /// <summary>The monsters near them: not stepped towards, and whose a fire may be; null: not looked at.</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>The game's difficulty, whose penalty is off their resistances; null: Normal's, none.</summary>
    public Func<Difficulty>? Difficulty { get; init; }

    /// <summary>Whether a hop is dear for the character (<see cref="SkillMana.IsDearHop"/>): a short way out is run then. Null: never.</summary>
    // (A Venom Lord's stream is 2 to 4 fire damage a touch, no life lost in 599 of 892 times in it, and each hop out of it was a quarter of a
    // young Sorceress's mana: from full to 24 % in the first two seconds back in the Chaos Sanctuary, run3997 12:02:29, 24 December 2026.)
    public Func<MainPlayer, bool>? HopIsDear { get; init; }

    /// <summary>Where their own town portal stands here, for one on foot (null: none known): a step out of fire or lightning stays by it where it can.</summary>
    public Func<MainPlayer, Point?>? Portal { get; init; }

    /// <summary>The way the character walks at this moment (<see cref="WalkMobility.Route"/>), empty when they walk none: one that leads out of dangerous ground soon is kept to. Null: never looked at.</summary>
    public Func<IReadOnlyList<Point>>? Way { get; init; }

    /// <summary>Where a cast of Teleport reaches in the window; null: anywhere.</summary>
    public TeleportPlanner? Casts { get; init; }

    /// <summary>
    /// Whether the straight way to <paramref name="to"/> leads into reach of a corpse that may be blown up: what lies there waits, as the character would be stepped out of it
    /// again before they are there.
    /// </summary>
    /// <param name="to">Where something lies.</param>
    // (Gold among the bodies before Nihlathak: gone for ten times and stepped back from each time, 27 s long, until the walk to the boss counted as stuck and the game was left at
    // 83 % life with Nihlathak hurt; run4526 17:22:57-17:23:43, 30 December 2026.)
    public bool LeadsAmongCorpses(Point to)
    {
        var player = _player.Player();
        return !player.Area.IsTown() && LeadsAmongCorpses(player.Position, to, Hazards(player));
    }

    /// <summary>Whether an enemy near the character blows up corpses, and one lies about whose blast would hurt them.</summary>
    /// <param name="player">The character.</param>
    // (Farther than the bodies are seen from: healed up for before its reach, not in it.)
    public bool BodiesToBlowUp(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Monsters?.CorpsesBlownUp(player.Position, SeenWithin + 15) is > 0 and var percent
            && _reader.ReadCorpses().Any(c => c.Mode == CorpseExplosionFollowUp.DeadMode && !c.IsPet && !c.IsMercenary && c.Position.DistanceTo(player.Position) <= SeenWithin
                && _hazards.Corpse(c, percent, player) is not null);
    }

    internal static bool LeadsAmongCorpses(Point from, Point to, IReadOnlyList<Hazard> hazards)
    {
        var corpses = hazards.Where(h => h.IsCorpse).ToList();
        var steps = Math.Max(1, (int)from.DistanceTo(to));
        return corpses.Count > 0 && Enumerable.Range(0, steps + 1).Any(i => new Point(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps) is var p && corpses.Exists(c => c.Burns(p)));
    }

    internal bool ResistsLightning(MainPlayer player) => _price.ResistsLightning(player);

    internal bool StandsSparks(MainPlayer player) => _price.StandsSparks(player);

    /// <summary>
    /// Whether the character stands in a fight they can only fight from nearby: one whose attacks reach no further (at arm's length, or a spell cast from
    /// close by, <see cref="ComesClose"/>), with a monster they can hurt within <paramref name="within"/>. Aimed bolts that they resist are no reason
    /// to leave it, as those who throw them strike all the way out and back in.
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="within">How near the monster is.</param>
    // (Out of the High Council's hydras and lightning, both resisted at the cap, for 1.3 to 2 s at a time and some 20 steps, with seven of them
    // striking: no hammer in 2.6 s and one in 2.7 s, 97 % to 65 % and 100 % to 52 % life; run4135 02:00:51-54 and 02:01:24-27, 26 December 2026.)
    // (And a Druid whose Tornado reaches 7, their fire resistance at the cap: out of the Council's hydras to 23 and 25 steps off, 8.1 s in one having taken 7 %
    // of their life; no attack in 15.9 s, and some ten in 38 s; run4357 15:49:08-15:49:24 and 15:52:28-15:53:06, 28 December 2026.)
    internal bool FightsHere(MainPlayer player, int within = Beside) => (!_profiles.For(player).Style.FightsFromAfar || ComesClose?.Invoke(player) == true)
        && Monsters?.Enemies(player.Position, within).Any(m => !Monsters.IsImmune(player, m)) == true;

    private const int Beside = 10;

    // A hydra shoots wherever they stand in its sight, so one who has to come close is out of it no sooner by leaving than by going on to those they fight.
    private const int OnTheWayTo = 30;

    /// <summary>Whether what the character casts now reaches so short that they have to come close (<see cref="CastReach.ComesClose"/>); null: never.</summary>
    public Func<MainPlayer, bool>? ComesClose { get; init; }

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The dangerous ground within <see cref="SeenWithin"/> of them that is not their own doing: enemy fire, poison, a storm,
    /// the spot a meteor comes down on (see <see cref="HazardReader"/>). A wide one is given as several points that cover it,
    /// so that <see cref="InFire"/>'s reach holds for each. Each kind is logged the first time it is seen.
    /// </summary>
    public IReadOnlyList<Point> GroundFire() => Cover(Hazards(_player.Player()));

    private static List<Point> Cover(IReadOnlyList<Hazard> hazards) => hazards.SelectMany(h => h.Cover()).Distinct().ToList();

    // (45: what a hop of theirs reaches, and the ground round where it ends. At 20 a landing beyond was chosen blind.)
    private const int SeenWithin = 45;

    private IReadOnlyList<Hazard> Hazards(MainPlayer player)
    {
        var hazards = new List<Hazard>();
        foreach (var missile in _reader.ReadMissiles())
        {
            var off = missile.Position.DistanceTo(player.Position);
            if (off > SeenWithin)
                break; // (nearest first)
            var name = missile.Name ?? $"missile {missile.Class}";
            // (Every kind seen once in the log: proof the missiles are read, and what is about.)
            if (_fireSeen.Add("any " + name))
                Log($"Missile seen: {name} at {missile.Position} ({off:F0} from them{(missile.IsGroundFire ? ", ground fire" : "")}).");
            if (_hazards.Read(missile, player) is not { } hazard)
                continue;
            if (_fireSeen.Add(name))
                Log($"{hazard.Words.Sentence} on the ground: {name} at {missile.Position} ({off:F0} from them).");
            hazards.Add(hazard);
        }

        foreach (var sentry in _reader.ReadSentries())
        {
            var off = sentry.Position.DistanceTo(player.Position);
            if (off > SeenWithin)
                break; // (nearest first)
            var hazard = _hazards.Sentry(sentry, player);
            if (_fireSeen.Add(hazard.Name))
                Log($"{hazard.Words.Sentence} where it stands: {sentry.Class} at {sentry.Position} ({off:F0} from them), kept off.");
            hazards.Add(hazard);
        }

        if (Monsters?.CorpsesBlownUp(player.Position, SeenWithin) is > 0 and var percent)
        {
            // (Lying still: one still falling, mode 0, is no corpse yet.)
            foreach (var corpse in _reader.ReadCorpses().Where(c => c.Mode == CorpseExplosionFollowUp.DeadMode && !c.IsPet && !c.IsMercenary))
            {
                if (corpse.Position.DistanceTo(player.Position) > SeenWithin)
                    break; // (nearest first)
                if (_hazards.Corpse(corpse, percent, player) is not { } hazard)
                    continue;
                if (_fireSeen.Add(hazard.Name))
                    Log($"{hazard.Words.Sentence}: {corpse.Class} at {corpse.Position} ({corpse.Position.DistanceTo(player.Position):F0} from them), {hazard.PerStep:F1} a step, kept off.");
                hazards.Add(hazard);
            }
        }

        return hazards;
    }

    /// <summary>
    /// How far a spot is from the ray that starts at a and goes through b (a beam cast from a at b): its distance to
    /// the line for a spot ahead of a, else its distance to a.
    /// </summary>
    public static double FromRay(Point a, Point b, Point p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, px = p.X - a.X, py = p.Y - a.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001 || px * dx + py * dy <= 0)
            return Math.Sqrt(px * px + py * py);
        return Math.Abs(px * dy - py * dx) / length;
    }

    /// <summary>True when a spot is within 3 of dangerous ground (as <see cref="GroundFire"/> gives it).</summary>
    public static bool InFire(Point p, IReadOnlyList<Point> fire)
    {
        ArgumentNullException.ThrowIfNull(fire);
        return fire.Any(f => p.DistanceTo(f) < 3);
    }

    /// <summary>
    /// Out of fire, poison or a storm when the character stands in it: at once, to the nearest spot clear of all of it (see
    /// <see cref="WayOut"/>), by Teleport when the character can. How long the character stood in each and the life it took are logged when the character is
    /// out. True when the character moved.
    /// </summary>
    /// <remarks>
    /// Asked at each step of everything the character does in the field (<see cref="Survival.FieldUpkeep"/>: a cast of a burst, a walk's
    /// step, a pick-up, a wait), not only between a fight's rounds. Never within its own move out.
    /// </remarks>
    public Task<bool> StepOutOfFireAsync(MainPlayer player, CancellationToken cancellationToken = default) => StepOutAsync(player, fighting: false, cancellationToken);

    // (In a fight's round the way walked before it is no way out.)
    internal async Task<bool> StepOutAsync(MainPlayer player, bool fighting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_stepping)
            return false;
        var hazards = player.Area.IsTown() ? [] : Hazards(player);
        // (What burns on the ground first: a hydra beside it is left only for what it takes.)
        var under = hazards.Where(h => h.Burns(player.Position)).OrderBy(h => h.Sight > 0 ? 1 : 0).ThenBy(h => h.At.DistanceTo(player.Position)).FirstOrDefault();
        NoteStanding(player, under);
        // (Not on through what was laid under them since, once it has taken a tenth of their life: each strike of a Death Mauler's tentacles is a new patch, and the character stood
        // five seconds among eight Maulers for it, 74 % to 43 % and out of the game; run4598 15:21:25, 31 December 2026. Of 110 times on through a fire 16 ended so within 8 s.)
        if (Now() >= _through)
            _laidThen = null;
        else if (under is not null && _laidThen is { } then && !then.Contains(under.At) && _gone - _goneThen >= AimedTakes)
        {
            (_through, _laidThen) = (DateTime.MinValue, null);
            Log($"{_gone - _goneThen}% of their life gone, and {under.Words.The} is a new one: out of it, not on through.");
        }

        if (under is null || Now() < _through || !WorthLeaving(under, player.LifePercent + _taken, player.LifePercent)
            // (A stream breathed at them too: two steps out of a Venom Lord's fire at 75 % resistance, 1.2 s and no life lost by it, with four
            // striking within 5 and not a hammer thrown, 74 % to 47 %; run4141 03:23:52-54, 26 December 2026.)
            // (Not for a corpse, whose blast is no less from close by: a caster steps aside for it.)
            || (under.IsCorpse && !_profiles.For(player).Style.FightsFromAfar && FightsHere(player))
            || (under.Sight > 0 && _price.ResistsFire(player) && FightsHere(player, OnTheWayTo))
            || (under.Sweeps && _price.ResistsFire(player) && FightsHere(player)))
            return false;
        // Back in the same patch the third time in a few seconds: what the character is after lies through it (the only way on, an item in
        // the flames). On through it then: in and out of it burns longer.
        _stepsOut.RemoveAll(s => Now() - s.At > BackAndForth);
        if (_stepsOut.Count(s => s.From.DistanceTo(player.Position) <= 8) >= 2)
        {
            _stepsOut.Clear();
            // (A stream breathed at them is aimed anew each second: a shot in between, not five seconds of standing in it.)
            _through = Now() + (under.Sweeps ? BetweenStreams : BackAndForth);
            (_laidThen, _goneThen) = (under.Sweeps ? null : [.. hazards.Select(h => h.At)], _gone);
            Log($"Into {under.Words.The} again and again: on through it.");
            return false;
        }

        var fire = Cover(hazards);
        var enemies = (Monsters?.Enemies(player.Position, 45) ?? []).Select(m => m.Position).ToList();
        var grid = _grid.GridHere();
        // (On foot, with monsters to fight: only a way out of their sight that is over in a second.)
        var onFoot = !_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true))
            && Monsters?.Enemies(player.Position, ThreatTracker.FightRange).Any(m => !Monsters.IsImmune(player, m)) == true;
        var outOfSight = OutOfThePackToo(grid, player, fire, hazards) ?? OutOfTheirSight(grid, player.Position, fire, enemies, hazards, onFoot ? ShortWay : LongestWay);
        if (onFoot && outOfSight is null && under.Sight > 0)
        {
            if (Now() - _foughtOn >= BackAndForth)
                Log($"In {under.Words.The} ({under.Name}, {under.At.DistanceTo(player.Position):F0} off) with no short way out of its sight: fighting on.");
            _foughtOn = Now();
            return false;
        }

        var byPortal = ByOwnPortal.Spots(Portal?.Invoke(player), player.Position);
        // (On the way home the step out leads on to the portal where it can; and a stream that is breathed after them is no reason to turn round from it. 17 from their portal at 56 %, 16
        // steps the other way out of a Venom Lord's stream, and out of the game at 36 %; run4585 11:32:01, 31 December 2026.)
        var left = _wayHome?.DistanceTo(player.Position);
        var homeward = _wayHome is { } door ? WayOutTo(grid, player.Position, fire, enemies, p => p.DistanceTo(door) < left) : null;
        if ((homeward ?? outOfSight ?? (byPortal is null ? null : WayOutTo(grid, player.Position, fire, enemies, byPortal)) ?? WayOut(grid, player.Position, fire, enemies)) is not { } to)
            return false;
        if (under.Sweeps && _wayHome?.DistanceTo(to) > left)
        {
            _through = Now() + BetweenStreams;
            Log($"Standing in {under.Words.The} ({under.Name}, {under.At.DistanceTo(player.Position):F0} off), {left:F0} from their portal: on to it, not out of the stream away from it.");
            return false;
        }

        if (_wayHome is { } home && player.Position.DistanceTo(home) <= AtTheWayHome
            && (to.DistanceTo(home) > BesideTheWayHome || !OpenWay.Past(grid.FindPath(player.Position, to) ?? [], [.. Monsters?.Enemies(player.Position, 45) ?? []])))
        {
            _through = Now() + BetweenStreams;
            Log($"Standing in {under.Words.The} ({under.Name}, {under.At.DistanceTo(player.Position):F0} off) beside their portal: into the portal, not {player.Position.DistanceTo(to):F0} away from it.");
            return false;
        }

        if (!fighting && !player.IsInAction && Way?.Invoke() is { Count: > 1 } ahead && !_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true))
            && LeadsOutIn(ahead, player.Position, fire) is { } steps && steps <= (grid.FindPath(player.Position, to)?.Count ?? 0) + AsSoon)
        {
            if (_onAlong != under.At)
                Log($"In {under.Words.The} ({under.Name}, {under.At.DistanceTo(player.Position):F0} off) at {player.Position}: on along the way, out of it in {steps} steps.");
            _onAlong = under.At;
            return false;
        }

        Log($"Standing in {under.Words.The} ({under.Name}, {under.At.DistanceTo(player.Position):F0} off) at {player.Position}: out to {to}.");
        // (A hop out of a pack is never run instead: the way leads through it.)
        var runs = HopIsDear?.Invoke(player) == true && !InThePack(player) && grid.FindPath(player.Position, to) is { } way
            && OpenWay.RunsInstead(true, player, way, [.. Monsters?.Enemies(player.Position, 45) ?? []]);
        _stepsOut.Add((player.Position, Now()));
        _stepping = true;
        try
        {
            // Teleported out when the character can (at once; a walk through burning ground burns on), else walked. (A step of its
            // own on the runner: the step the character was at comes back when the character is out; in town the panel still told "stepping
            // out of the fire".)
            // (Stage 29 of the architecture's migration: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
            await Steps.RunAsync(async ct =>
            {
                await Steps.MarkAsync($"stepping out of {under.Words.The}", ct).ConfigureAwait(false);
                if (runs)
                    await _movement.MoveAsync(new MoveRequest(to) { Fleeing = true, Cast = false }, cancellationToken: ct).ConfigureAwait(false);
                else
                    await _movement.EscapeAsync(to, cancellationToken: ct).ConfigureAwait(false);
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _stepping = false;
        }

        var after = _player.Player();
        NoteStanding(after, Hazards(after).FirstOrDefault(h => h.Burns(after.Position)));
        return true;
    }

    // So many steps more out of it along the way the character walks are no reason to turn aside: a third of a second's run, and the way back to it is saved.
    // (Three steps aside out of blizzards in seven seconds on a run through the Worldstone Keep, each said to take 7 % of their life, 18 steps got on in all, and then eighteen monsters
    // about them: 88 % to 30 % in 2 s and out of the game; run4611 16:07:38-16:07:45, 1 January 2027.)
    private const int AsSoon = 5;

    // The patch last gone on through along the way, told once.
    private Point? _onAlong;

    // How near the way the character has to be to be on it.
    private const int OnTheWay = 4;

    // After how many steps along the way it is well clear of all that burns; null when it never is, or the character is not on it.
    internal static int? LeadsOutIn(IReadOnlyList<Point> way, Point at, IReadOnlyList<Point> fire)
    {
        var here = Enumerable.Range(0, way.Count).MinBy(i => way[i].DistanceTo(at));
        if (way[here].DistanceTo(at) > OnTheWay)
            return null;
        for (var i = here; i < way.Count; i++)
            if (fire.All(f => way[i].DistanceTo(f) >= 5))
                return i - here;
        return null;
    }

    /// <summary>
    /// While what this returns is not disposed, the character is on the way into their portal at <paramref name="portal"/>: beside it, no step out of
    /// dangerous ground leads away from it.
    /// </summary>
    // (At 60 % with ten Venom Lords about, their portal just up, the character walked 12 off out of a Venom Lord's stream, through them, and died
    // a step short of it a second later; run4003 13:49:07, 24 December 2026. A portal lets them in some 0.8 s after it shows.)
    internal IDisposable OnTheWayHome(Point portal)
    {
        _wayHome = portal;
        return new WayHome(this);
    }

    private sealed class WayHome(HazardService hazards) : IDisposable
    {
        public void Dispose() => hazards._wayHome = null;
    }

    private Point? _wayHome;

    // This near their portal the character is at it, and a step aside goes no farther from it than that.
    private const int AtTheWayHome = 12;
    private const int BesideTheWayHome = 4;

    private static readonly TimeSpan BackAndForth = TimeSpan.FromSeconds(5);

    // How long a stream is stood in after two steps out of one: a cast's time.
    private static readonly TimeSpan BetweenStreams = TimeSpan.FromMilliseconds(600);

    private readonly List<(Point From, DateTime At)> _stepsOut = [];
    private DateTime _through = DateTime.MinValue;

    // Where dangerous ground lay as the character went on through it, and what had gone of their life by then (null: not going on through any).
    private HashSet<Point>? _laidThen;
    private int _goneThen;

    // What has gone of their life in all, in percent, what came back not counted.
    private int _gone;
    private bool _stepping;
    private (DateTime Since, int? Life, Hazard Hazard)? _standing;

    // What went of their life since they came into it, each loss by itself: what a potion gives back meanwhile was taken all the same.
    // (In a Fetish Shaman's fire, 56 % to 30 % and a rejuvenation drunk: 99 %, more than they came with, and so 1.5 s in it, casting on; run4572 06:11:54-06:11:56, 31 December 2026.)
    private int _taken;
    private int? _lastLife;
    private DateTime _looked;

    // Not looked for this long: the fight was over, or the game was left, and what the character stood in then is no longer known.
    // ("Out of the fire after 22132 ms in it: life 40% to 2%", the 22 s being a new game's loading; the life of the game before made the next one's first stream worth a
    // flight. run4474 00:09:35, 30 December 2026.)
    private static readonly TimeSpan Unlooked = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Whether dangerous ground is worth a step out: what burns on the ground always; a hydra or a trap, that shoots at the character
    /// wherever they stand in its sight, and a stream a monster breathes at them wherever they go, once a tenth of their life has gone since they came near it.
    /// </summary>
    /// <param name="under">What the character stands in.</param>
    /// <param name="before">Their life as they came into it, in percent (null: not known).</param>
    /// <param name="now">Their life now, in percent.</param>
    // (Out of a hydra 132 times in a day of play, 201 s of running, 117 times unhurt and 53 % of a life lost in all; and before Baal's Council the
    // Druid ran from one hydra to the next at 100 % life, a cast every four seconds, while the Council healed; run4091 13:06:14-13:06:44,
    // 25 December 2026.)
    // (A stream too: out of one 4408 times in all the runs kept, 3136 of them 1 % of their life or less poorer; before Baal's fourth wave 15 times in
    // 31 s, their life at 78 % throughout and one Venom Lord of nine dead by the end; run4117 22:41:42-22:42:13, 25 December 2026.)
    internal static bool WorthLeaving(Hazard under, int? before, int? now)
    {
        ArgumentNullException.ThrowIfNull(under);
        return under.Sight <= 0 && !under.Sweeps || before - now >= AimedTakes;
    }

    private const int AimedTakes = 10;

    // How long the character stood in it and the life it cost (with whatever else hit them meanwhile), logged once the character is out: to be
    // compared from run to run.
    private void NoteStanding(MainPlayer player, Hazard? under)
    {
        if (Now() - _looked > Unlooked)
            _standing = null;
        _looked = Now();
        var lost = Math.Max(0, _lastLife - player.LifePercent ?? 0);
        _gone += lost;
        _taken = _standing is null || under is null ? 0 : _taken + lost;
        _lastLife = player.LifePercent;
        if (under is not null)
            _standing ??= (Now(), player.LifePercent, under);
        else if (_standing is { } stood)
        {
            _standing = null;
            Log($"Out of {stood.Hazard.Words.The} ({stood.Hazard.Name}) after {(Now() - stood.Since).TotalMilliseconds:F0} ms in it: life {stood.Life}% to {player.LifePercent}%.");
        }
    }

    /// <summary>
    /// The nearest spot the character can get to that is clear of <paramref name="fire"/>, 5 or more from any of it: one not beside a
    /// monster and with a line to the nearest of them (the character fights on from there) first, then one not beside a monster, then
    /// any; null when there is none within 24 steps.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="fire">The dangerous ground, as <see cref="GroundFire"/> gives it.</param>
    /// <param name="enemies">Where the monsters stand.</param>
    public static Point? WayOut(MapGrid grid, Point at, IReadOnlyList<Point> fire, IReadOnlyList<Point> enemies)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(fire);
        ArgumentNullException.ThrowIfNull(enemies);
        return WayOutTo(grid, at, fire, enemies, there: null) ?? (grid.FindPathTo(at, p => fire.All(f => p.DistanceTo(f) >= 5), maxLength: 24) is { Count: > 1 } way ? way[^1] : null);
    }

    // The way out to a spot no monster is at, of those given (null: any).
    private static Point? WayOutTo(MapGrid grid, Point at, IReadOnlyList<Point> fire, IReadOnlyList<Point> enemies, Func<Point, bool>? there)
    {
        Point? target = enemies.Count == 0 ? null : enemies.MinBy(e => e.DistanceTo(at));
        bool Free(Point p) => fire.All(f => p.DistanceTo(f) >= 5) && there?.Invoke(p) != false;
        Point? To(Func<Point, bool> good) => grid.FindPathTo(at, good, maxLength: 24) is { Count: > 1 } way ? way[^1] : null;
        // 7 from every monster first; only when no such spot is within reach, no nearer a monster than the character is now. (The
        // nearer distance alone, with a Zealot 2 off, let a step out of a hydra lead in among the Zealots: 98% to 57% in two
        // seconds, the High Council, 17 December 2026.)
        foreach (var keep in new[] { 7, Math.Min(7, target is { } near ? near.DistanceTo(at) : 7) }.Distinct())
        {
            bool Apart(Point p) => enemies.All(e => p.DistanceTo(e) >= keep);
            if (((target is { } shot ? To(p => Free(p) && Apart(p) && grid.IsLineClear(p, shot, RangedPositioning.MissileHalfWidth)) : null)
                    ?? To(p => Free(p) && Apart(p))) is { } apart)
                return apart;
        }

        return null;
    }

    // Out of a hydra's or a trap's patch: first beyond the reach of the bolts of every one about (Hazard.Sight), within a hop,
    // clear of fire and 7 from every monster; none such, WayOut. (Travincal, 17 December 2026, 19:10:15-19:10:24: seven steps
    // out of the Council's hydras, each 5 to 10 from the last one and in reach of the others, 100% to 48% without a cast.)
    internal static Point? OutOfTheirSight(MapGrid grid, Point at, IReadOnlyList<Point> fire, IReadOnlyList<Point> enemies, IReadOnlyList<Hazard> hazards, int longest = LongestWay)
    {
        var shooting = hazards.Where(h => h.Sight > 0).ToList();
        if (shooting.Count == 0)
            return null;
        bool Good(Point p) => shooting.All(h => p.DistanceTo(h.At) > h.Sight) && fire.All(f => p.DistanceTo(f) >= 5) && enemies.All(e => p.DistanceTo(e) >= 7);
        return grid.FindPathTo(at, Good, maxLength: longest) is { Count: > 1 } way ? way[^1] : null;
    }

    // How many steps the way out of the sight of hydras is at most: a hop's, and a second's run for one on foot who has monsters to fight.
    // (Kessra ran 20 to 25 steps out of the Council's in 13 of 17 times: in their fire for the whole of the 3 to 5 s, the next one beside them 2 to 9 s later, and once eleven
    // seconds of it without an attack, 97 % to 23 % of their life; run4455 20:13:25-20:15:13 and run4457 20:50:02-20:50:14, 29 December 2026.)
    internal const int LongestWay = 30, ShortWay = 10;

    // When the character last fought on in one, for the log.
    private DateTime _foughtOn;

    // With a pack about them the hop out of its fire goes clear of the pack as well: the cast is the same one, and the step of 5 left them where
    // they were. (Decrepified among eight Venom Lords, out of a stream to a spot 5 away and beside the same lords: 100 % to 47 % in 2 s
    // and out of the game; run4028 21:56:54, 24 December 2026.)
    // (With none well clear of them all, the clearest there is, as the hop out of a deadly pack itself has it: in a corner by Lord De Seis the hop
    // went 3 off instead, beside the seven Doom Knights running up, 98 % to dead in a second; run4034 22:46:21, 24 December 2026.)
    private Point? OutOfThePackToo(MapGrid grid, MainPlayer player, IReadOnlyList<Point> fire, IReadOnlyList<Hazard> hazards)
    {
        if (Monsters is not { } monsters || !InThePack(player))
            return null;
        List<Monster> about = [.. monsters.Enemies(player.Position, OutOfThePack.Reach + 45)];
        bool Good(Point p) => Casts?.Reaches(player.Position, p) != false && fire.All(f => p.DistanceTo(f) >= 5) && hazards.All(h => h.Sight <= 0 || p.DistanceTo(h.At) > h.Sight);
        return OutOfThePack.LandingAhead(grid, player, about, monsters, Good) ?? OutOfThePack.LandingAhead(grid, player, about, monsters, Good, null, OutOfThePack.DeadlyClear);
    }

    // About them by the end of the hop's cast and one more, not only as it begins. (Ten Venom Lords of the Infector's, extra fast, ran up as the character
    // stepped 5 out of a flame: two hops broken off by their blows, 91 % to 42 % in 2 s; run4031 22:18:52, 24 December 2026.)
    private bool InThePack(MainPlayer player)
    {
        if (Monsters is not { } monsters)
            return false;
        var casts = 2 * player.CastingFrames / 25.0;
        return monsters.Enemies(player.Position, 45).Count(m => m.Position.DistanceTo(player.Position) - monsters.Comes(m, casts) <= OutOfThePack.Close) >= OutOfThePack.Pack
            && _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true));
    }

    /// <summary>
    /// Where a hop aimed at <paramref name="to"/> lands instead when that is dangerous ground: the nearest walkable spot within
    /// 14 of it well clear (5 or more from any of it, as <see cref="WayOut"/>), else within 8 just clear, no nearer a monster;
    /// <paramref name="to"/> itself when it is clear, or nothing better is there.
    /// </summary>
    /// <param name="to">The landing meant.</param>
    /// <param name="reached">Whether a cast from where the character stands reaches a spot (any, when null).</param>
    public Point ClearLanding(Point to, Func<Point, bool>? reached = null)
    {
        var fire = GroundFire();
        if (!InFire(to, fire))
            return to;
        var grid = _grid.GridHere();
        var enemies = (Monsters?.Enemies(to, 20) ?? []).Select(m => m.Position).ToList();
        // (6 from every monster first, then no nearer one than the landing meant: as WayOut.)
        // (Well clear first: a landing moved by one step to a storm's very edge had the character in it, 94 % to 62 % life; Travincal in Hell,
        // run4218 04:36:56, 27 December 2026. 14: from a storm's middle, 8 wide, to 5 beyond it.)
        Point? Clear(double keep, double off, int within) => Enumerable.Range(-within, (2 * within) + 1)
            .SelectMany(x => Enumerable.Range(-within, (2 * within) + 1).Select(y => new Point(to.X + x, to.Y + y)))
            .Where(p => p.DistanceTo(to) <= within).OrderBy(p => p.DistanceTo(to))
            .Where(p => fire.All(f => p.DistanceTo(f) >= off) && grid.IsWalkable(p) && enemies.All(e => e.DistanceTo(p) >= keep) && (reached?.Invoke(p) ?? true))
            .Select(p => (Point?)p).FirstOrDefault();
        var beside = Math.Min(6, enemies.Select(e => e.DistanceTo(to)).DefaultIfEmpty(6).Min());
        var clear = Clear(6, 5, 14) ?? Clear(6, 3, 8) ?? Clear(beside, 5, 14) ?? Clear(beside, 3, 8);
        if (clear is null)
            return to;
        Log($"The landing at {to} burns: {clear} instead.");
        return clear.Value;
    }

    // How soon a heavy blow would land for a dodge to be a hop well clear, in seconds: the hop and a cast after it.
    private const double HeavyWithin = 1;

    // From how many others within a shot's reach a dodge is a hop well clear too.
    private const int Thrown = 3;

    /// <summary>
    /// Enemy lightning within 6 of them (Diablo's red lightning, a Storm Caster's bolts, a lightning enchanted
    /// monster's charged bolts): out of its way at once, to a spot 7 or more from every bolt and, with a boss
    /// <paramref name="from"/>, off the line from it to them (a beam goes on along it); by Teleport when the character can. At
    /// most once every 0.6 s. True when the character moved.
    /// </summary>
    public async Task<bool> DodgeLightningAsync(MainPlayer player, Monster? from = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Now() - _lastLightningDodge < TimeSpan.FromMilliseconds(600))
            return false;
        // Dodged a moment ago with their life still good: a shot first. (Tal Rasha's Tomb, run2879 07:48:58-07:49:00: the Steel
        // Weevils' lightning dodged every 0.6 s, five teleports and no attack, the champion the character fought left at 42 %.)
        // (Not off a boss's line: their beam hits too hard to stand in for a shot.)
        if (from is null && Now() - _lastLightningDodge < AgainWithin && player.LifePercent >= AgainBelowLife)
            return false;
        var bolts = new List<Missile>();
        foreach (var missile in _reader.ReadMissiles())
        {
            if (missile.Position.DistanceTo(player.Position) > 6)
                break; // (nearest first)
            if (_hazards.Strikes(missile, player))
                bolts.Add(missile);
        }

        if (bolts.Count == 0)
            return false;
        var grid = _grid.GridHere();
        var fire = GroundFire();
        // Not into the others: a bolt costs less than their blows. With no such spot, only where no pack stands. (Out of the bolts of Lord De Seis's
        // guards and in among five of them, Doom Knights: 100 % to 36 % life and out of the game; run4042 00:11:34, 25 December 2026.)
        var others = Monsters?.Enemies(player.Position, 45).Where(m => m.Id != from?.Id).Select(m => m.Position).ToList() ?? [];
        // Nor to where one whose blow the character should not take is as soon as they are: with one of those coming, a hop has the landing of every hop out, clear of where
        // each will be. (Past Geleb Flamefinger, 18 off, 30 steps out of their sparks, and Geleb at arm's length: 75 % to 21 % under Amplify Damage; run4223 05:55:11,
        // 27 December 2026.)
        // (Nor among several that are there to throw the next: seven steps on, six of Pitspawn Fouldog's guard still about, and dead; run4227 06:17:26.)
        var clear = Monsters is { } monsters && (others.Count(o => o.DistanceTo(player.Position) <= D2Dotnet.Data.MonsterStrength.ShotReach) >= Thrown || monsters.HeavyBlowWithin(player, HeavyWithin)) && _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true))
            ? OutOfThePack.LandingAhead(grid, player, [.. monsters.Enemies(player.Position, OutOfThePack.Reach + 45)], monsters,
                p => bolts.All(b => p.DistanceTo(b.Position) >= 7) && !InFire(p, fire) && (from is null || FromRay(from.Position, player.Position, p) >= 6), reach: RangedPositioning.CastRange)
            : null;
        var way = clear is { } landing ? [player.Position, landing]
            : (ByOwnPortal.Spots(Portal?.Invoke(player), player.Position) is { } byPortal ? Way(0, byPortal) ?? Way(OutOfThePack.PackByBoss - 1, byPortal) : null)
              ?? Way(0) ?? Way(OutOfThePack.PackByBoss - 1);
        IReadOnlyList<Point>? Way(int beside, Func<Point, bool>? there = null) => grid.FindPathTo(player.Position, p => bolts.All(b => p.DistanceTo(b.Position) >= 7) && p.DistanceTo(player.Position) >= 5
                && (others.Count == 0 || others.Count(o => p.DistanceTo(o) <= OutOfThePack.Close) <= beside)
                && !InFire(p, fire) && there?.Invoke(p) != false && (from is null || FromRay(from.Position, player.Position, p) >= 6 && p.DistanceTo(from.Position) >= 12),
            maxLength: 30);
        if (way is not { Count: > 1 })
            return false;
        _lastLightningDodge = Now();
        Log($"Lightning at them ({string.Join(", ", bolts.Select(b => b.Name).Distinct())}, the nearest {bolts[0].Position.DistanceTo(player.Position):F0} off): out of its way to {way[^1]}.");
        // (Stage 29 of the architecture's migration: IMovement.Escape, a quick teleport with the fight's mana too, else a straight run.)
        await Steps.RunAsync(async ct =>
        {
            await Steps.MarkAsync("out of the lightning", ct).ConfigureAwait(false);
            await _movement.EscapeAsync(way[^1], cancellationToken: ct).ConfigureAwait(false);
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }
}
