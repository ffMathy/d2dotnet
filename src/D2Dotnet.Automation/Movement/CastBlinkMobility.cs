using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Movement;

// Stage 50 of the architecture's migration: TeleportMobility's cast and its hop telemetry (stage 28's, from the SampleBot's
// Bot.Teleport.cs: TeleportTo, TimedTeleport, _lastHopEnd, _lastCastStart, _hopGapMs, _failedHopMs, _failedHops and the
// line that sums a trip's hops up), moved verbatim with their comments into a base, so a second blink cast the same way
// (the Warlock's Blade Warp) shares them. What a blink differs in is its own: the skill, its name and verbs in the log
// lines (Teleport's lines are word for word the old ones), the game's cooldown between casts (none for Teleport), and how
// long a cast that has not moved them is waited on (Teleport's 0.8 and 1.5 s).
// Stage 61: the cast and the hop are asynchronous (CastToAsync, TimedHopAsync), each wait awaited on the clock with the
// same duration and name, a token passed down; the caster's select awaited, not bridged. The trip's time a hop adds to is
// a TripCastTime (an async method takes no ref); nothing else changed.

/// <summary>
/// A blink cast as the right skill (.claude/rules/class-profiles.md): the skill selected by its key, the cursor on the
/// spot, a right click, their moving waited for; each hop of a trip timed, and the trip's hops summed up.
/// </summary>
public abstract partial class CastBlinkMobility : IMobility
{
    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly SkillKeyBinder _skillKeys;
    private readonly IScreenAim _aim;
    private readonly AreaArrivalGuard _arrival;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly CastTiming _timing;
    private readonly ILogger _logger;

    private DateTime _lastCastStart = DateTime.MinValue;

    /// <summary>The blink cast through <paramref name="caster"/>, the click through <paramref name="input"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="mana">The mana rule of the casts.</param>
    /// <param name="skillKeys">The skill keys, bound again when a key did not select its skill.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="caster">Selects the skill as the right skill by its key.</param>
    /// <param name="input">The aim and the right click.</param>
    /// <param name="reader">What was hovered when a cast went.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="timing">How long a cast's animation lasts.</param>
    /// <param name="logger">The log lines.</param>
    // (Stage 69, step 8: what the ILegacyMovement seam gave, its player, CanCast, SkillKeyFailed, Aim, ToScreen and
    // NoteFirstMove, are the library's HeartbeatPlayer, SkillMana, SkillKeyBinder, IScreenAim and AreaArrivalGuard.)
    protected CastBlinkMobility(HeartbeatPlayer player, SkillMana mana, SkillKeyBinder skillKeys, IScreenAim aim, AreaArrivalGuard arrival,
        ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock,
        CastTiming timing, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(skillKeys);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(arrival);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(timing);
        (_player, _mana, _skillKeys, _aim, _arrival) = (player, mana, skillKeys, aim, arrival);
        (_caster, _input, _reader, _clock, _timing) = (caster, input, reader, clock, timing);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// Where a hop from the first spot to the second lands instead when the second is dangerous ground (fire, poison); asked of
    /// every hop, whatever it is for. Null: landings are taken as they are.
    /// </summary>
    public Func<Point, Point, Point>? ClearLanding { get; init; }

    /// <summary>Told of each landing (null: nobody is).</summary>
    public BlinkLandings? Landings { get; init; }

    /// <summary>Asked before each blink, with its landing: a blast cast there first when what chases them will be there as it lands (null: nothing).</summary>
    public Func<Point, CancellationToken, Task>? BeforeHop { get; init; }

    /// <summary>Holds no unit as hovered while a blink is cast (<see cref="Steps.IUnitTargeter.HoldNone"/>); null, or null from it: the cursor's is waited off.</summary>
    public Func<IDisposable?>? HoverNone { get; init; }

    /// <summary>Whether a unit is held as hovered, by an attack or a click the blink came in the middle of (<see cref="Steps.IUnitTargeter.Holds"/>); null: never.</summary>
    public Func<bool>? UnitHeld { get; init; }

    // A landing this far from its point went elsewhere (the game moves one a few steps at most, to where there is room).
    private const int Astray = 8;

    /// <summary>The skill cast.</summary>
    public abstract SkillId Skill { get; }

    /// <summary>The skill's name in the log lines ("Teleport").</summary>
    protected abstract string Name { get; }

    /// <summary>What the character is doing, for the first move's note ("teleporting").</summary>
    protected abstract string Moving { get; }

    /// <summary>What the character did, for the trip's line ("Teleported").</summary>
    protected abstract string Moved { get; }

    /// <summary>The game's wait between two casts of the skill, from skills.txt (<see cref="D2Dotnet.Data.SkillTrait.Cooldown"/>: none for Teleport, 0.8 s for Blade Warp).</summary>
    public TimeSpan Cooldown => Cooldowns?.Invoke(Skill) ?? TimeSpan.Zero;

    /// <summary>Each skill's cooldown, from the game's tables (<see cref="D2Dotnet.Data.SkillTrait.Cooldown"/>); null: none known.</summary>
    public Func<SkillId, TimeSpan>? Cooldowns { get; init; }

    /// <summary>
    /// The casts of every skill and their cooldowns: a hop is noted there, and none is clicked while the game still shows the character waiting for
    /// the skill. Null: only the table's time is waited.
    /// </summary>
    // (Blade Warp's 20 frames are 0.8 s, counted here from before the click; the game was still cooling at the next hop's click and took none of
    // them: 14 in 17 s across the Blood Moor, half a second and more each, run4155 08:42:25-08:42:41, 26 December 2026.)
    public SkillCooldowns? Casts { get; init; }

    /// <summary>True while the game would take no cast of the skill yet (none with no cooldown, as Teleport).</summary>
    public bool IsCooling => CoolsFor > TimeSpan.Zero;

    /// <summary>How long until the game takes the next cast of the skill.</summary>
    protected TimeSpan CoolsFor => Casts?.CoolsFor(Skill) ?? TimeSpan.Zero;

    /// <summary>Whether the skill gets from a spot to another (a thrown blade is stopped by a wall between); null: it gets everywhere.</summary>
    // (37 of the 50 casts of Blade Warp that moved nobody between the Dark Wood and the Tower's third level went at a landing behind a wall,
    // 1.1 s each; run4156 08:56-08:59, 26 December 2026.)
    public Func<Point, Point, bool>? WayOpen { get; init; }

    /// <summary>
    /// How long a skill's missile takes over a distance (<see cref="Combat.CastReach.FlightTime"/>), for a blink whose blade flies before the character
    /// moves; null, or zero from it: they move as the cast ends.
    /// </summary>
    // (A cast of Blade Warp was called failed 0.15 s after its animation, its blade still under way: 10 of 12 "did not move" landed where they were
    // aimed, 14 to 18 off, the next hop then going back from there; run4167 12:34-12:36, 26 December 2026. 902 such lines that day.)
    public Func<SkillId, double, TimeSpan>? FlightTime { get; init; }

    // Their mode casting: seen after the click, the cast is the blink's (the click waits for any other action's end).
    private const string Casting = "10";

    // Their mode standing still, out of town; and how soon a cast that was taken shows in it.
    private const string Standing = "1";

    // Their mode while a blow stops them (hit recovery): the cast under way is gone.
    private const string Struck = "4";

    // The clicks one cast gets, and how long the character stands after a cast that ended before its landing counts as refused.
    private const int MostClicks = 3;
    private static readonly TimeSpan CastEnded = TimeSpan.FromMilliseconds(150);

    private static readonly TimeSpan CastTaken = TimeSpan.FromMilliseconds(400);

    /// <summary>How long a cast that has not moved them is waited on before it counts as failed.</summary>
    /// <param name="quick">Travelling: the short wait.</param>
    protected virtual TimeSpan MoveWait(bool quick) => TimeSpan.FromMilliseconds(quick ? 800 : 1500);

    /// <inheritdoc/>
    public MobilityKind Kind => MobilityKind.Blink;

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills => _required ??= [Skill];

    private IReadOnlyList<SkillId>? _required;

    /// <inheritdoc/>
    public abstract bool CanCrossHiddenWalls { get; }

    /// <summary>How long a cast's animation lasts.</summary>
    public CastTiming Timing => _timing;

    /// <summary>When the last cast went (the next waits out its animation).</summary>
    public DateTime LastCastStart => _lastCastStart;

    /// <summary>
    /// Out of town with the skill and the mana for a cast (the mana kept for the fight spent on it too when fleeing): no
    /// skill works in a town.
    /// </summary>
    public virtual bool CanUse(MoveContext context) =>
        !context.Player.Area.IsTown() && _mana.CanCast(context.Player, Skill, context.Fleeing);

    /// <summary>The skill and the mana for a cast with the fight's kept (in a town too: asked ahead of a trip).</summary>
    public virtual bool Has(MainPlayer player) => _mana.CanCast(player, Skill, false);

    /// <inheritdoc/>
    public abstract double Score(MoveContext context, Point to);

    /// <summary>A blink to <paramref name="to"/>; fleeing, the quick one with the fight's mana too.</summary>
    public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) =>
        CastToAsync(to, quick: context.IsQuick, fleeing: context.Fleeing, cancellationToken: cancellationToken);

    /// <summary>
    /// Blinks to the point (the skill on a skill key and the mana for it): the skill selected as the right skill, the
    /// cursor on the point, a right click. True once the character has moved; false when the character cannot cast it or did not move.
    /// Fleeing, the mana kept for the fight is spent on it too (see <see cref="SkillMana.CanCast"/>).
    /// </summary>
    /// <param name="point">Where to.</param>
    /// <param name="quick">Travelling: a cast that has not moved them soon failed (<see cref="MoveWait"/>).</param>
    /// <param name="raw">The cursor where the point is, on screen or not (else brought closer when off screen).</param>
    /// <param name="fleeing">Out of a danger: the mana kept for the fight spent on it too.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> CastToAsync(Point point, bool quick = false, bool raw = false, bool fleeing = false,
        CancellationToken cancellationToken = default) => CastCore(point, quick, raw, fleeing, again: false, cancellationToken);

    /// <summary>Whether a hop from <paramref name="start"/> at <paramref name="point"/> that ended at <paramref name="at"/> went elsewhere: far from the point, and not nearer to it by half the way.</summary>
    // (At a monster beside them that the game had picked for one frame: two hops of 36 and 24 steps ended 4 and 7 steps from their start, taken for hops made; the second was the way
    // out of five Blood Lords and Burning Souls, 45 % to 18 % life in the second after; run4297 02:11:09 and 02:11:48, 28 December 2026.)
    // (As far as the hop was to go, but another way: two of 12 and 20 steps ended 17 and 20 from their points, in among the Pit Lords they were cast to get out of, 51 % to 28 %
    // life; run4304 03:47:05 and 03:47:07, 28 December 2026.)
    internal static bool WentElsewhere(Point start, Point point, Point at) =>
        at.DistanceTo(point) > Astray && at.DistanceTo(point) > start.DistanceTo(point) / 2;

    // Again: the same hop once more, from where the first one ended, with nothing held as hovered whatever the game says is.
    private async Task<bool> CastCore(Point point, bool quick, bool raw, bool fleeing, bool again, CancellationToken cancellationToken)
    {
        var player = _player.Player();
        // No skill works in a town: in Kurast Docks two casts that could not move their cost 10 s.
        if (player.Area.IsTown())
            return false;
        if (!again && BeforeHop is { } before)
        {
            await before(point, cancellationToken).ConfigureAwait(false);
            player = _player.Player();
        }
        if (!_mana.CanCast(player, Skill, fleeing))
        {
            // (One without the skill at all is asked too, a Druid with 706 mana driven off by a pack, and is no word worth.)
            if (player.Skills.ContainsKey(Skill))
                Log(_logger, $"No {Name}: not the mana for it ({player.GetStat(StatId.Mana)}).");
            return false;
        }

        if (_caster.KeyFor(Skill) is null)
        {
            Log(_logger, $"No {Name}: it has no key.");
            return false;
        }

        // (Asked before the cooldown is waited out.)
        if (WayOpen?.Invoke(player.Position, point) == false)
        {
            Log(_logger, $"No {Name}: a wall between {player.Position} and {point}.");
            return false;
        }

        // (Stage 50: a skill with a cooldown (Blade Warp's 0.8 s) cast again within it does nothing, and the cast would be
        // waited on for nothing: the rest of the cooldown is waited out first. None for Teleport.)
        if (Cooldown > TimeSpan.Zero && _lastCastStart + Cooldown is var cooled && Now() < cooled)
            await _clock.DelayAsync(cooled - Now(), $"{GetType().Name}.Cooldown", cancellationToken).ConfigureAwait(false);

        // (Stage 20 of the architecture's migration: the select is the library's SkillCaster, SkillSelectTiming.Travel: up to
        // 500 ms, the key again once in a while, as one lost to a stun or a frame changed nothing.)
        if (await _caster.SelectRightAsync(player, Skill, SkillSelectTiming.Travel, "TeleportTo", cancellationToken).ConfigureAwait(false) is not RightSkillSelection.Selected)
        {
            Log(_logger, $"No {Name}: its key did not make it the right skill (it is {_player.Player().RightSkill}).");
            await _skillKeys.KeyFailedAsync(Skill, cancellationToken).ConfigureAwait(false);
            return false;
        }

        var start = player.Position;
        if (ClearLanding is { } clear)
            point = clear(start, point);
        // (Raw: the cursor where the point is, on screen or not: what the game makes of one off screen, measured.)
        if (raw)
            _input.AimAtWorld(_aim.ToScreen(start, point));
        else
            _aim.Aim(start, point, aimHeight: 0);
        _lastCastStart = Now();
        // (For a cast that does not move them: what was hovered when it went, and their modes while it was waited for: the
        // High Council's lightning took them from 76% to 20% beside them after one such cast, and why it failed is open.)
        // (The ground, not a unit: GroundCasts.)
        var hovered = HoverNone is not null ? null : await GroundCasts.UntilNoMonsterHoveredAsync(_reader.ReadHover, _clock, "TeleportTo.Hover", cancellationToken).ConfigureAwait(false);

        // (Still in an action the game finishes before it takes another (a cast, an attack, a blow's recovery): the click would
        // be lost, then waited on until that action ended and clicked again, 650 ms for a hop of 330 with Hephasto at their heels,
        // run3541 13:12:33 to 13:12:55, a third of their hops. Clicked as soon as it ends instead, its end read from their mode; the
        // cap is the longest action's, for a mode the game never leaves.)
        if (_player.Player().IsInAction)
            await _clock.UntilAsync(() => !_player.Player().IsInAction, GameFrames.LongestAction, "TeleportTo.ActionEnds", cancellationToken).ConfigureAwait(false);

        // (And still cooling, by the game's own word: the click would be lost.)
        if (Casts is { } casts && casts.Cooling(Skill))
            await _clock.UntilAsync(() => !casts.Cooling(Skill), MoveWait(quick), "TeleportTo.Cooling", cancellationToken).ConfigureAwait(false);

        // (Moved meanwhile, by a blow or the end of the hop before: aimed anew, the cursor being where the point was from the spot before.)
        if (!raw && _player.Player().Position is var stands && stands != start)
        {
            start = stands;
            _aim.Aim(start, point, aimHeight: 0);
        }

        // (The mana asked again after the waits, as the leap does: one that drains it may have taken it meanwhile, and a cast
        // with too little goes nowhere, "I need mana"; an Apparition drained a Barbarian's to 0 while their leap waited, run3691
        // 01:43:49.)
        if (!_mana.CanCast(_player.Player(), Skill, fleeing: true))
            return false;

        // (In a pack the cursor is always on one of them: waited off for two frames in vain, the cast went at that monster and moved the character
        // nowhere, the cast lost: 15 of the 64 hops that failed in runs 4000 to 4033, among them the hop away at 54 % that ended the try at Lord
        // De Seis, run4033 22:36:56, 24 December 2026. Held as hovering nothing until the character has moved.)
        // (Nor at one held as hovered by the attack the hop came in the middle of, its hold not written yet as the hover was read: a hop out of Baal's second wave at 58 %
        // went among its mummies, 32 % a second later; run4294 01:45:47, 28 December 2026.)
        using var none = HoverNone is { } hold && ((hovered = _reader.ReadHover()) is not null || UnitHeld?.Invoke() == true || again) ? hold() : null;
        if (HoverNone is not null && none is null && hovered is not null)
            hovered = await GroundCasts.UntilNoMonsterHoveredAsync(_reader.ReadHover, _clock, "TeleportTo.Hover", cancellationToken).ConfigureAwait(false);

        // (Still in the last cast or a step when the click goes: that one's end says nothing of this cast.)
        var busy = _player.Player().Mode.ToString() != Standing;
        var modes = new List<string>();
        var mana = _player.Player().GetStat(StatId.Mana) ?? 0;
        _input.RightClick();
        Casts?.Cast(Skill);
        // Up to 1.5 s: slowed (Duriel's Holy Freeze, a cold blow) the cast takes longer than the 0.7 s first waited, and
        // a walk then started over it.
        // (Travelling, 0.8 s: a cast that has not moved them by then failed; else 1.5, for one slowed by Holy Freeze.)
        // (Stage 50: the blink's own waits, MoveWait: Teleport's are those.)
        // (And 0.4 s when the character only stands: a cast that was taken shows in their mode at once, a click that was lost never
        // does. Hephasto beside them, 1.5 s waited on one, 70% of their life gone meanwhile.)
        var deadline = Now() + MoveWait(quick);
        var lost = Now() + CastTaken;
        var (clicks, acted, struck) = (1, busy, false);
        // (Its missile's flight, waited for once the cast is through: the move comes as it lands.)
        var flight = FlightTime?.Invoke(Skill, start.DistanceTo(point)) ?? TimeSpan.Zero;
        var thrown = false;
        var atMonster = false;
        DateTime? cast = null;
        while (Now() < deadline)
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "TeleportTo", cancellationToken).ConfigureAwait(false);
            var now = _player.Player();
            // (Moved: more than 4 off, or, for a hop shorter than that, at least half of it and nearer the point. A hop of 3 out of
            // the fire landed where it was aimed and was taken for one that did not move: cast again and again in the fire, 465 of
            // 531 "No Teleport" in runs 2700 to 2739 were hops under 5, the one of run2739 06:37:37 among them, before their death.)
            if (now.Position.DistanceTo(start) > 4
                || now.Position.DistanceTo(start) >= start.DistanceTo(point) / 2 && now.Position.DistanceTo(point) < start.DistanceTo(point))
            {
                if (!again && !raw && Cooldown == TimeSpan.Zero && WentElsewhere(start, point, now.Position) && _mana.CanCast(now, Skill, fleeing: true))
                {
                    Log(_logger, $"{Name} went elsewhere: from {start} at {point}, to {now.Position}, {now.Position.DistanceTo(start):0} from its start{(none is null ? "" : ", held as hovering nothing")}: cast again.");
                    return await CastCore(point, quick, raw, fleeing: true, again: true, cancellationToken).ConfigureAwait(false) || _player.Player().Position.DistanceTo(start) > 4;
                }

                Landings?.Landed(now.Position);
                // (Told: where it went instead is what shows a cast that went at a monster.)
                if (now.Position.DistanceTo(point) is > Astray and var off)
                    Log(_logger, $"{Name} landed {off:0} off its point: from {start} at {point}, to {now.Position}{(none is null ? "" : ", held as hovering nothing")}.");
                // (A fifth of the Blade Warps move nobody, 902 to 3,546 on 26 December 2026, over ground the map holds open: where those that go went
                // from and to is what tells them apart.)
                if (Cooldown > TimeSpan.Zero)
                    Log(_logger, $"{Name} went: from {start} at {point}, {start.DistanceTo(point):0.0} off, to {now.Position}.");
                return true;
            }

            var mode = now.Mode.ToString();
            if (modes.Count == 0 || modes[^1] != mode)
                modes.Add(mode);
            if (mode != Standing)
            {
                (acted, cast) = (true, null);
                struck |= mode == Struck;
                thrown |= mode == Casting;
                continue;
            }

            // Cast through, and the character stands where the character stood: a landing the game refuses (its move comes with the cast's end;
            // a moment for it).
            if (acted && !struck)
            {
                var ended = thrown ? CastEnded + flight : CastEnded;
                if (cast is null)
                {
                    cast = Now();
                    if (thrown && cast.Value + ended is var lands && lands > deadline)
                        deadline = lands;
                }

                if (Now() - cast.Value <= ended)
                    continue;
                // (It went at the monster under the cursor, held as hovering nothing or not: the game picks its hovered unit anew each frame, and
                // now and then between two of the writes. Cast once more, from where the character stands now. Two hops of 18 and 24 steps ended
                // 2 steps off beside a monster, the second in the middle of four Zealots, their death two seconds later; run4210 02:59:09 and
                // run4215 03:46:37, 27 December 2026.)
                atMonster = hovered is { Type: UnitType.Monster } && clicks < MostClicks && _mana.CanCast(now, Skill, fleeing: true);
                if (atMonster)
                    _aim.Aim(now.Position, point, aimHeight: 0);
                else if (!busy || thrown)
                    break;
            }

            // Struck meanwhile, the cast is broken off; or the click did nothing at all (the character only stands). Once more at
            // once, the aim and the skill as they are, and waited for anew: walking from a champion beside them instead cost
            // their life, and a landing was left out of the path for a blow that broke the cast off.
            if (!struck && !acted && Now() < lost)
                continue;
            if (clicks == MostClicks)
                break;
            clicks++;
            Log(_logger, atMonster
                ? $"{Name}: the cast went at the monster under the cursor: cast again."
                : struck
                ? $"{Name}: a blow broke the cast off: cast again."
                : acted ? $"{Name}: the click came while the character was still at something else: clicked again."
                : $"{Name}: the click was not taken in {CastTaken.TotalMilliseconds:0} ms (the character only stands; right skill {now.RightSkill}): clicked again.");
            _input.RightClick();
            (lost, deadline, acted, struck, busy, thrown, atMonster) = (Now() + CastTaken, Now() + MoveWait(quick), false, false, false, false, false);
        }

        Log(_logger, $"No {Name}: cast at {point} but the character did not move (from {start}, {start.DistanceTo(point):0.0} off it, now at {_player.Player().Position}; their modes while waited for: {string.Join(" ", modes)}; mana {mana} -> {_player.Player().GetStat(StatId.Mana)}; hovered at the cast: {hovered?.ToString() ?? "nothing"}).");
        return false;
    }

    // What the time between two hops of a trip went to, by what the character did then; what the character stopped for (a fight, a rest) apart.
    private sealed class Trip
    {
        public readonly Dictionary<string, double> GapParts = [], GapNow = [];
        public DateTime? LastHopEnd, PartSince;
        public double HopGapMs, FailedHopMs, StoppedMs;
        public int FailedHops, Stops;
        public bool Stopped;
    }

    private Trip _trip = new();

    /// <summary>
    /// What is done in the middle of a trip and may hop itself (a pick-up, a chest, a trip to town to sell): its hops are its
    /// own, and all of it is <paramref name="part"/> of the trip it was done on.
    /// </summary>
    public IDisposable Aside(string part) => new AsideOf(this, part);

    private sealed class AsideOf : IDisposable
    {
        private readonly CastBlinkMobility _blink;
        private readonly Trip _outer;
        private readonly string _part;

        public AsideOf(CastBlinkMobility blink, string part)
        {
            (_blink, _outer, _part) = (blink, blink._trip, part);
            blink._trip = new();
        }

        public void Dispose()
        {
            _blink._trip = _outer;
            _blink.NotePart(_part);
        }
    }

    /// <summary>
    /// What the character did since the last hop landed, or since the last such note, on a trip: <paramref name="part"/> of the time
    /// between two hops; for a <paramref name="stop"/> (a fight, a rest, a potion) that whole gap is no waste.
    /// </summary>
    public void NotePart(string part, bool stop = false)
    {
        if (_trip.LastHopEnd is not { } end)
            return;
        var now = Now();
        _trip.GapNow[part] = _trip.GapNow.GetValueOrDefault(part) + (now - (_trip.PartSince ?? end)).TotalMilliseconds;
        (_trip.PartSince, _trip.Stopped) = (now, _trip.Stopped | stop);
    }

    /// <summary>
    /// A blink on a trip, its time added up: the cast (one that moved them) to <paramref name="ms"/>, the casts that did
    /// not, and the gap since the last one ended (what the walk did between the hops).
    /// </summary>
    /// <param name="to">The landing.</param>
    /// <param name="ms">The trip's time in casts that moved them, added to.</param>
    /// <param name="raw">The cursor where the landing is, on screen or not.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> TimedHopAsync(Point to, TripCastTime ms, bool raw = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ms);
        _arrival.NoteFirstMove(_player.Player().Area, Moving);
        // Not within the last cast's animation (13 frames at 0% cast rate, about half a second): a cast then is lost,
        // the hop counted failed after 0.8 s, and a walk step taken (2 to 3.6 s between hops).
        // (Stage 41 of the architecture's migration: the frames of their faster cast rate's breakpoint, read now.)
        // (Stage 50: nor within the skill's cooldown, when it has one longer than the animation.)
        NotePart("the rest");
        var ready = _lastCastStart + (Cooldown > _timing.For(_player.Player()) ? Cooldown : _timing.For(_player.Player()));
        if (Now() < ready)
            await _clock.DelayAsync(ready - Now(), "TimedTeleport", cancellationToken).ConfigureAwait(false);
        NotePart("the last cast's end");
        var start = Now();
        if (_trip.LastHopEnd is { } end)
        {
            if (_trip.Stopped)
                (_trip.StoppedMs, _trip.Stops) = (_trip.StoppedMs + (start - end).TotalMilliseconds, _trip.Stops + 1);
            else
                _trip.HopGapMs += (start - end).TotalMilliseconds;
            // (Only now: what comes after a trip's last hop is no pause between two.)
            foreach (var (part, spent) in _trip.GapNow)
                _trip.GapParts[part] = _trip.GapParts.GetValueOrDefault(part) + spent;
        }

        _trip.GapNow.Clear();
        _trip.Stopped = false;
        var moved = await CastToAsync(to, quick: true, raw: raw, cancellationToken: cancellationToken).ConfigureAwait(false);
        var took = (Now() - start).TotalMilliseconds;
        if (moved)
        {
            ms.Add(took);
            (_trip.LastHopEnd, _trip.PartSince) = (Now(), null);
        }
        else
        {
            _trip.FailedHopMs += took;
            _trip.FailedHops++;
        }

        return moved;
    }

    /// <summary>
    /// The end of a trip with <paramref name="hops"/> blinks in it: their times summed up in one line, and the telemetry
    /// started again for the next trip.
    /// </summary>
    /// <param name="target">Where the trip went.</param>
    /// <param name="hops">The blinks that moved them.</param>
    /// <param name="teleportMs">Their time in casts.</param>
    public void EndTrip(Point target, int hops, double teleportMs)
    {
        Log(_logger, $"{Moved} {(hops == 1 ? "once" : $"{hops} times")} on the way to {target}: a cast {teleportMs / hops / 1000:F2} s, "
            + $"between hops {(hops - 1 > _trip.Stops ? _trip.HopGapMs / (hops - 1 - _trip.Stops) / 1000 : 0):F2} s, {_trip.FailedHops} casts that did not move them ({_trip.FailedHopMs / 1000:F1} s)"
            + (_trip.Stops > 0 ? $", {_trip.Stops} stops of {_trip.StoppedMs / 1000:F1} s" : "")
            + (_trip.GapParts.Where(p => p.Value >= 10).OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value:0}").ToList() is { Count: > 0 } parts ? $"; between them, ms: {string.Join(", ", parts)}." : "."));
        _trip = new();
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
