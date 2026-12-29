using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Movement;

// Stage 46 of the architecture's migration (.claude/rules/roles-and-registration.md): the Barbarian's Leap as a way of moving. New: nothing leapt
// before. A leap is a jump to a spot within its reach, over the monsters in between (it knocks those round the landing
// back), but not through a wall: so it is a Dash (MobilityKind), not a Blink, and none of the rules that ask for a blink
// (the moat, the curse's hops, the hops past packs on the way, Diablo's beam) take it, and it crosses no hidden wall. It
// is the way out of a danger (an escape, fleeing: preferred to the run), and the next try when a walk did not get them
// there (walked first otherwise: a leap is no faster than running at one point, and costs mana). The cast is
// Teleport's: Leap made the right skill by its key, the cursor on the landing, a right click, their moving waited for.
// (Stage 61: the leap is asynchronous, LeapToAsync and MoveToAsync, the waits awaited on the clock as they were.)

/// <summary>
/// Leap (a Barbarian's): a jump to a spot within its reach along a clear line, cast with the right button. The way out of
/// a danger, and the next try when the walk did not get them there.
/// </summary>
public sealed partial class LeapMobility : IMobility
{
    /// <summary>Told of each landing (null: nobody is).</summary>
    public BlinkLandings? Landings { get; init; }

    /// <summary>Asked before each leap, with its landing: a blast cast there first when what chases them will be there as it lands (null: nothing).</summary>
    public Func<Point, CancellationToken, Task>? BeforeHop { get; init; }

    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly SkillKeyBinder _skillKeys;
    private readonly IScreenAim _aim;
    private readonly AreaArrivalGuard _arrival;
    private readonly IPlayerGrid _grid;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>Leap cast through <paramref name="caster"/>, the click through <paramref name="input"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="mana">The mana rule of the casts.</param>
    /// <param name="skillKeys">The skill keys, bound again when a key did not select its skill.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="caster">Selects Leap as the right skill by its key.</param>
    /// <param name="input">The right click.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">The log lines.</param>
    // (Stage 69, step 8: what the ILegacyMovement seam gave, its player, CanCast, SkillKeyFailed, Aim, NoteFirstMove and
    // GridHere, are the library's HeartbeatPlayer, SkillMana, SkillKeyBinder, IScreenAim, AreaArrivalGuard and IPlayerGrid.)
    public LeapMobility(HeartbeatPlayer player, SkillMana mana, SkillKeyBinder skillKeys, IScreenAim aim, AreaArrivalGuard arrival,
        IPlayerGrid grid, ISkillCaster caster, IGameInput input, IGameClock clock, ILogger<LeapMobility>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(skillKeys);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(arrival);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _mana, _skillKeys, _aim, _arrival, _grid) = (player, mana, skillKeys, aim, arrival, grid);
        (_caster, _input, _clock) = (caster, input, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The shortest leap worth a cast, in subtiles (shorter: a step).</summary>
    public const int ShortestLeap = 3;

    /// <summary>
    /// Where a leap from the first spot to the second lands instead when the second is dangerous ground (fire, poison), as
    /// <see cref="CastBlinkMobility.ClearLanding"/>. Null: landings are taken as they are.
    /// </summary>
    public Func<Point, Point, Point>? ClearLanding { get; init; }

    /// <summary>The game's hovered unit (<c>GameReader.ReadHover</c>): a leap waits until no monster is under its landing's aim.</summary>
    public Func<HoveredUnit?>? Hovered { get; init; }

    /// <summary>As <see cref="CastBlinkMobility.HoverNone"/>.</summary>
    public Func<IDisposable?>? HoverNone { get; init; }

    /// <summary>As <see cref="CastBlinkMobility.UnitHeld"/>.</summary>
    public Func<bool>? UnitHeld { get; init; }

    /// <inheritdoc/>
    public MobilityKind Kind => MobilityKind.Dash;

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills { get; } = [SkillId.Leap];

    /// <summary>False: a leap goes over monsters and low obstacles, not through a wall.</summary>
    public bool CanCrossHiddenWalls => false;

    /// <summary>
    /// How far a leap reaches with <paramref name="points"/> in Leap, in subtiles: the skill's description's yards (4.6 at
    /// a point, rising with diminishing returns towards 20: 7 at two points, 9 at three, 11.3 at five), at two thirds of
    /// a yard a subtile, less one so the landing is not at the very edge. 0 without a point.
    /// </summary>
    /// <remarks>
    /// (The game's diminishing returns, <c>110 * n / (n + 6)</c> percent of the way from the first point's reach to the
    /// last, over the points past the first. The yards read from the skill's description in the guides; unproven live:
    /// stage 46's deferred check measures a leap.)
    /// </remarks>
    public static int Reach(int points)
    {
        if (points <= 0)
            return 0;
        var past = points - 1;
        var yards = 4.6 + (20 - 4.6) * Math.Min(1, 110.0 * past / (past + 6) / 100);
        return (int)Math.Floor(yards * 1.5) - 1;
    }

    /// <summary>
    /// Where a leap from <paramref name="from"/> towards <paramref name="to"/> lands: the first landing of the fewest leaps
    /// there (<see cref="MapGrid.FindLeapPath"/>: over water, the void and objects such as crates, never through a wall).
    /// Null when there is no such way, or its first leap is shorter than <see cref="ShortestLeap"/>.
    /// </summary>
    // (Aimed along the straight line before, a landing in the next room was cast at and they did not move: 6 of 19 leaps in the
    // Catacombs, runs 3667-3669, 19 December 2026. The user: "leap can't jump between rooms across walls", and "some things
    // can be jumped over but not walked on. For instance a crate.")
    public static Point? Landing(MapGrid grid, Point from, Point to, int reach) =>
        Leaps(grid, from, to, reach) is [var first, ..] && from.DistanceTo(first) >= ShortestLeap ? first : null;

    // The fewest leaps from one spot to another, the goal last; null when there is no way by leaps or no reach.
    private static IReadOnlyList<Point>? Leaps(MapGrid grid, Point from, Point to, int reach)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return from.DistanceTo(to) < ShortestLeap || reach < ShortestLeap ? null : grid.FindLeapPath(from, to, reach);
    }

    /// <summary>
    /// Where to leap first on the way to <paramref name="to"/>, when the way by leaps is shorter than walking
    /// <paramref name="walkSteps"/> steps there (a river, a ledge or a row of crates the walk goes round); null when
    /// walking is as quick, they cannot leap now, or there is no way by leaps.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="to">Where they are going.</param>
    /// <param name="walkSteps">The steps of the walking way there.</param>
    public Point? Shortcut(MapGrid grid, Point to, int walkSteps)
    {
        var player = _player.Player();
        if (!CanUse(new MoveContext(player)) || walkSteps <= WalkedAnyway)
            return null;
        if (Leaps(grid, player.Position, to, Reach(Points(player))) is not [var first, ..] leaps || player.Position.DistanceTo(first) < ShortestLeap)
            return null;
        // A leap takes about as long as running its length, and a little more for its wind-up and landing.
        var byLeaps = 0.0;
        var at = player.Position;
        foreach (var landing in leaps)
            (byLeaps, at) = (byLeaps + at.DistanceTo(landing) + StepsPerLeap, landing);
        return byLeaps < walkSteps ? first : null;
    }

    // What a leap costs besides its length, in steps run: its wind-up and landing.
    private const int StepsPerLeap = 4;

    // A walk this short is walked: no leap saves time on it.
    private const int WalkedAnyway = 12;

    /// <summary>Out of town with a point in Leap and the mana for a cast (no skill works in a town).</summary>
    public bool CanUse(MoveContext context) => !context.Player.Area.IsTown() && Has(context.Player, context.Fleeing);

    /// <summary>A point in Leap and the mana for a cast (in a town too: asked ahead of a trip).</summary>
    public bool Has(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Has(player, fleeing: false);
    }

    private bool Has(MainPlayer player, bool fleeing) =>
        Points(player) > 0 && _mana.CanCast(player, SkillId.Leap, fleeing);

    /// <summary>
    /// Above a run when fleeing (it clears the monsters off the landing, and is over in a moment); else below the walk,
    /// tried only once the walk did not get them there.
    /// </summary>
    public double Score(MoveContext context, Point to) => context.Fleeing ? 1.5 : 0.5;

    /// <summary>A leap towards <paramref name="to"/> (as far as it reaches); true once the character has moved.</summary>
    public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) =>
        LeapToAsync(to, cancellationToken);

    /// <summary>
    /// Leaps towards <paramref name="to"/>: Leap selected as the right skill, the cursor on the landing (as far along the
    /// line as it reaches, walkable and in sight), a right click. True once the character has moved; false when there is no landing,
    /// the character cannot cast it, or did not move within a second.
    /// </summary>
    public async Task<bool> LeapToAsync(Point to, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        if (player.Area.IsTown())
            return false;
        var reach = Reach(Points(player));
        if (Landing(_grid.GridHere(), player.Position, to, reach) is not { } landing)
            return false;
        if (ClearLanding is { } clear)
            landing = clear(player.Position, landing);
        if (BeforeHop is { } before)
            await before(landing, cancellationToken).ConfigureAwait(false);
        if (_caster.KeyFor(SkillId.Leap) is null)
        {
            Log(_logger, "No Leap: it has no key.");
            return false;
        }

        if (await _caster.SelectRightAsync(player, SkillId.Leap, SkillSelectTiming.Travel, "LeapTo", cancellationToken).ConfigureAwait(false) is not RightSkillSelection.Selected)
        {
            Log(_logger, $"No Leap: its key did not make it the right skill (it is {_player.Player().RightSkill}).");
            await _skillKeys.KeyFailedAsync(SkillId.Leap, cancellationToken).ConfigureAwait(false);
            return false;
        }

        _arrival.NoteFirstMove(player.Area, "leaping");
        var start = player.Position;
        _aim.Aim(start, landing, aimHeight: 0);
        // (The ground, not a unit: GroundCasts.)
        HoveredUnit? hoveredAtCast = null;
        if (HoverNone is null && Hovered is { } hovered)
            hoveredAtCast = await GroundCasts.UntilNoMonsterHoveredAsync(hovered, _clock, "LeapTo.Hover", cancellationToken).ConfigureAwait(false);
        // (Still in a swing, a blow's recovery or a cast: the right click is lost. Mode 7, a swing, at the cast of each leap out
        // of a poison cloud that did not move them, run3678 23:28:03. Clicked as soon as it ends, as the teleport does; the
        // longest action caps a mode the game never leaves.)
        if (_player.Player().IsInAction)
            await _clock.UntilAsync(() => !_player.Player().IsInAction, GameFrames.LongestAction, "LeapTo.ActionEnds", cancellationToken).ConfigureAwait(false);
        // (The mana asked again after the waits: one that drains it took it all meanwhile, and the leap went out at 0 %, "I
        // need mana", a second lost in the lightning; an Apparition, run3691 01:43:49.)
        if (!_mana.CanCast(_player.Player(), SkillId.Leap, fleeing: true))
            return false;
        using var none = HoverNone is { } hold && ((hoveredAtCast = Hovered?.Invoke()) is not null || UnitHeld?.Invoke() == true) ? hold() : null;
        if (HoverNone is not null && none is null && hoveredAtCast is not null)
            hoveredAtCast = await GroundCasts.UntilNoMonsterHoveredAsync(Hovered!, _clock, "LeapTo.Hover", cancellationToken).ConfigureAwait(false);
        var modeAtCast = _player.Player().Mode;
        _input.RightClick();
        // (A leap's flight is over in well under a second; slowed, longer: the second caps it. Until the character moved, looked at as
        // the clock polls: every 60 ms before.)
        if (await _clock.UntilAsync(() => _player.Player().Position.DistanceTo(start) >= 2, TimeSpan.FromSeconds(1), "LeapTo", cancellationToken).ConfigureAwait(false))
        {
            Landings?.Landed(_player.Player().Position);
            // (Beside the "No Leap" lines, the leaps that went: their length and the mode at the cast, to tell the two apart.)
            Log(_logger, $"Leapt: cast towards {landing}, {start.DistanceTo(landing):F1} off, from mode {modeAtCast}, at {Points(_player.Player())} points.");
            return true;
        }

        // (Why, to find the cause: four leaps of 4 out of a poison cloud did not move them, run3675 23:00:12-41.)
        var now = _player.Player();
        Log(_logger, $"No Leap: cast towards {landing} but the character did not move (at {now.Position}; mode {modeAtCast} at the cast, {now.Mode} now; "
            + $"right skill {now.RightSkill} at {Points(now)} points, mana {now.ManaPercent}%, the line {(_grid.GridHere().IsLineClear(start, landing, CollisionMap.LeapFlight) ? "clear" : "blocked")}, "
            + $"landing walkable {_grid.GridHere().IsWalkable(landing)}, hovered {(hoveredAtCast is { } h ? $"{h.Type} {h.Id.Value}" : "nothing")}).");
        return false;
    }

    private static int Points(MainPlayer player) => player.Skills.TryGetValue(SkillId.Leap, out var points) ? points.Learned : 0;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
