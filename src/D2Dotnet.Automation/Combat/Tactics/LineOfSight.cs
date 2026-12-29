using D2Dotnet.Game;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the wall between them, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the closed door the DoorOnLine found (and could not try) is the
// tick's (FightContext.ClosedDoor), the move the IMovement's (stage 29), the teleport's hop the planner's options.

/// <summary>
/// A wall (or a closed door) between them and the target: to the nearest spot with a clear shot, else round the wall
/// towards it, never into a crowd.
/// </summary>
public sealed class LineOfSight : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly RangedPositioning _positioning;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly int _teleportHop;
    private readonly ILogger _logger;

    /// <summary>Moves for a shot past a wall through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near them and where the walk leads.</param>
    /// <param name="positioning">The way to a clear shot.</param>
    /// <param name="movement">The walk, else a quick teleport.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="teleportHop">How far one teleport goes along a path, in steps (the planner's <c>TeleportOptions.Hop</c>).</param>
    /// <param name="logger">The log lines.</param>
    public LineOfSight(MonsterQueries monsters, RangedPositioning positioning, IMovement movement, IActivityReporter reporter, int teleportHop,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(positioning);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _positioning, _movement, _reporter, _teleportHop) = (monsters, positioning, movement, reporter, teleportHop);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1100;

    /// <summary>The ground a fight holds: while held, no move round a wall leaves it. Null: never held.</summary>
    public HeldGround? Ground { get; init; }

    /// <summary>
    /// The clock the character waits through for a crowd round the wall to come into their line, up to <see cref="WaitRound"/>; null:
    /// the target given up at once.
    /// </summary>
    public IGameClock? Clock { get; init; }

    /// <summary>Their build: one who casts from afar, on foot, shoots another in line before going round a wall (null: never asked).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <summary>The targets the fight has given up, never turned to (null: none known).</summary>
    public TargetBlacklist? Blacklist { get; init; }

    /// <summary>What picks the next monster: one it passes over for now is not turned to (null: not asked).</summary>
    public SummonersFirstSelector? Selector { get; init; }

    /// <summary>Whether a hop is dear for the character (<see cref="SkillMana.IsDearHop"/>): the way to a shot is walked then. Null: never.</summary>
    public Func<MainPlayer, bool>? HopIsDear { get; init; }

    // A way longer than one run at a time is hopped by one who can: a cast takes 0.3 s, the run eight steps a second, and each run ends in
    // another look. (Ysmira, with Teleport and full mana, went round rocks 30 runs in 5 of 10.5 s for one cast at a Siege Beast, and gave up a
    // cage's door after 17 of them without a shot; 424 of 6,115 s of the fights of runs 4200 to 4249, 27 December 2026.)
    internal const int OneRun = 8;

    // How clear of every monster such a hop lands, in subtiles: two blows' reach and a step.
    internal const int ClearOfThem = 10;

    private bool OnFootFirst(MainPlayer player, int steps) => steps <= OneRun || HopIsDear?.Invoke(player) == true;

    /// <summary>Which of them shoot, and so never come round the wall (null: not known, all are waited for).</summary>
    public Shooters? Shooters { get; init; }

    /// <summary>Their life of late: a hold in which it falls is over (null: the hold lasts <see cref="WaitRound"/>).</summary>
    public Survival.VitalsHistory? Vitals { get; init; }

    /// <summary>How long the character holds their ground for a crowd round the wall to come to them, before the target is given up.</summary>
    // (Given up at once, the fight came to nothing and the walk went on into the crowd: five Scarabs round the bend of the
    // Maggot Lair's tunnel, "no shot after 0,1 s" for each, the walk stalled on them three times and the game left, run3745
    // 23:27:36-57, 20 December 2026. Dung Soldiers walk two yards a second: four seconds bring them round a bend.)
    public static readonly TimeSpan WaitRound = TimeSpan.FromSeconds(4);

    /// <summary>How often the character looks again while the character waits for them.</summary>
    public static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(200);

    // None of them any nearer for so long: they do not come, and the hold is over. (The slowest walk three subtiles in it, as the Dung
    // Soldiers above. 4 s stood for an Oblivion Knight walking away, five others about to shoot at; run3873, 21:04:52, 22 December 2026.)
    private static readonly TimeSpan NoneNearerFor = TimeSpan.FromSeconds(1);

    // The fight that waits, and since when: a new fight waits anew. How near the target was at its nearest by the way, the nearest of the
    // crowd as the crow flies, and when either last came nearer.
    private (FightSession? Fight, DateTime Since, int Way, double Crowd, DateTime Nearer) _waiting;

    // The last hold that nobody came to: where the character stood, how near the nearest of the crowd was, and when. The next target
    // in the same crowd is not waited for all over again (two Black Locusts, 1.4 s and then 1.3 s at the same bend, run3903
    // 09:22:24-26; two Hollow Ones, 09:15:48-50; 23 December 2026).
    private (Point Here, double Crowd, DateTime At)? _noneCame;

    /// <summary>Where a trapper's traps get to past a wall (null: the character goes round it for a clear line).</summary>
    public CastReach? Shots { get; init; }

    /// <summary>Whether one that raises the others is walked to round the wall all the same (<see cref="RaiserReach.WalksTo"/>); null: never.</summary>
    public RaiserReach? Raisers { get; init; }

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        var closedDoor = context.ClosedDoor;
        // A wall between them: to the nearest spot with a clear shot from a distance, not up to the monster (in
        // cluttered ground the line only clears right next to it); with none near, round the wall towards it.
        // After a few such moves without a cast (the wide check too strict among rocks and bushes), the thin line
        // is enough.
        // (By what stops the skill the character would cast: ground that cannot be walked on, for one that runs along it.)
        var stoppedBy = _positioning.StoppedBy(player, monster);
        var blocked = closedDoor is not null || (session.MovesWithoutAttack < 4
            ? !grid.IsLineClear(player.Position, monster.Position, RangedPositioning.MissileHalfWidth, stoppedBy)
            : !grid.IsLineClear(player.Position, monster.Position, stoppedBy));
        if (!blocked)
            return TacticResult.Pass;

        // The ground held (HeldGround): no move off it for a shot; the cast goes from here, or the fight's own give-up ends it.
        if (Ground?.Now is not null)
            return TacticResult.Pass;

        // A trapper's traps see past the wall from beside it: thrown there, no walk round it, unless they do it nothing from there.
        if (closedDoor is null && session.TrapsInVain is not { TooLong: true } && Shots?.TrapsGetTo(player, monster, grid) == true)
            return TacticResult.Pass;

        // Another they can shoot from here: that one first, and round the wall once none is left (as Approach does for one out of range).
        // (Only where the choice of the next target sees the wall too: ground that merely stops their skill would be picked again at once.)
        // (One who can hop as well: the hop to a shot at it came before this one (ToTheRaiser), and had no landing. Ysmira walked 8 s and then 4 s
        // round the temple of Travincal after Geleb Flamefinger, who is let go of by none of the rules for the others, with a curser and four
        // more of the Council in reach and hardly a cast: 9 attacks in 30.7 s; run4218 04:31:46-04:32:17, 27 December 2026.)
        if (Profiles?.For(player).Style.FightsFromAfar == true
            && !grid.IsLineClear(player.Position, monster.Position, RangedPositioning.MissileHalfWidth)
            && AnotherTarget.Instead(_monsters, Blacklist, player, monster, grid, context.Reach,
                AnotherTarget.RankOutOfReach(session.KillFirst, player, Profiles, _movement, AnotherTarget.CrowdInReach(_monsters, player, monster, context.Reach)), Selector) is { } inLine)
        {
            Log($"Not round the wall to {name} ({player.Position.DistanceTo(monster.Position):F0} away): {inLine.Class} is in their line, {player.Position.DistanceTo(inLine.Position):F0} off; that one first.");
            session.Another = inLine;
            return TacticResult.End("another in range");
        }

        session.MovesWithoutAttack++;
        if (session.MovesWithoutAttack <= 4 && _positioning.WayToClearShot(grid, monster, _monsters.Enemies(player.Position, 40).ToList(), context.Reach - 1) is { Count: > 1 } shot)
        {
            await Steps.MarkAsync($"to a clear shot at {session.Said}", cancellationToken).ConfigureAwait(false);
            // Walked, else (held behind a tomb pillar: moves that never moved them, 11 s standing) teleported
            // straight to the spot with the shot.
            // (Stage 29 of the architecture's migration: IMovement.Move, the straight run first, then a quick teleport.)
            if ((await _movement.MoveAsync(new MoveRequest(shot[Math.Min(8, shot.Count - 1)]) { CastTo = shot[^1], OnFootFirst = OnFootFirst(player, shot.Count), Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false))
                == MobilityKind.Blink)
                Log($"Teleported to a clear shot at {name}, to {shot[^1]} ({shot.Count} steps).");
            return TacticResult.Handled;
        }

        if (grid.FindPath(player.Position, monster.Position) is not { Count: > 1 } path)
        {
            return TacticResult.End("no way to it");
        }

        // Never round the wall into a crowd (MonsterQueries.Crowding): where the walk leads (8 steps on), the target is given
        // up and the fight comes to them.
        var ahead = path[Math.Min(8, path.Count - 1)];
        // (A few that only shoot are no crowd to keep out of: round the wall to them. Three holds of 4 s one after the other at two
        // Bone Archers in the Jail, full life and mana, and not one came round, run3853 16:06:10-22, 22 December 2026.)
        if (_monsters.Crowding(ahead, id) is { Count: > 0 } crowd && Shooters?.ToWalkUpTo(monster, crowd, player.Area, context.Reach) != true
            && !Approach.GoesIn(player, context.Reach, crowd, _monsters, Vitals, Clock?.Time.GetUtcNow().UtcDateTime ?? default) && Raisers?.WalksTo(player, monster, grid) != true)
        {
            // Held where the character is, for them to come round into their line; given up only when they do not. (Not for
            // those that only shoot: they never come. Nor for a crowd none of whom the character can hurt: fifteen Doom Knights were let come round for 3.4 s for a
            // shot at an Oblivion Knight, and the mercenary was dead among them; run4060 04:33:30-04:33:34, 25 December 2026.)
            if (crowd.Count(m => _monsters.IsImmune(player, m)) < OutOfThePack.PackByBoss && Shooters?.NoneComes(monster, crowd, player.Area) != true && Clock is { } clock && clock.Time.GetUtcNow().UtcDateTime is var now)
            {
                var nearest = crowd.Min(m => m.Position.DistanceTo(player.Position));
                if (_noneCame is { } last && now - last.At < WaitRound && player.Position.DistanceTo(last.Here) <= 3 && nearest > last.Crowd - 1)
                {
                    Log($"Round the wall to {name}: {crowd.Count + 1} monsters where the way leads ({ahead}), and none came just now; not walking into them.");
                    return TacticResult.End("no shot");
                }

                if (!ReferenceEquals(_waiting.Fight, session))
                {
                    _waiting = (session, now, path.Count, nearest, now);
                    Log($"Round the wall to {name}: {crowd.Count + 1} monsters where the way leads ({ahead}); holding here up to {WaitRound.TotalSeconds:F0} s for them to come round.");
                }

                // (Hit while standing there, by those that do not come: 100 % to 69 % in one hold under four Burning Dead
                // Archers in the Sewers, run3853 16:26:27-31.)
                if (path.Count < _waiting.Way || nearest <= _waiting.Crowd - 1)
                    _waiting = _waiting with { Way = Math.Min(path.Count, _waiting.Way), Crowd = Math.Min(nearest, _waiting.Crowd), Nearer = now };
                var coming = now - _waiting.Nearer < NoneNearerFor;
                var hit = player.LifePercent is { } life && Vitals is { } vitals && vitals.HighestWithin(now, now - _waiting.Since, life) - life >= TakeCover.Fallen;
                if (hit)
                    Log($"Holding for {name} to come round costs life ({player.LifePercent}% now): no longer.");
                if (!hit && coming && now - _waiting.Since < WaitRound && now < session.Deadline)
                {
                    session.MovesWithoutAttack--;
                    await Steps.MarkAsync($"letting {session.Said} come round the wall", cancellationToken).ConfigureAwait(false);
                    await clock.DelayAsync(LookEvery, "LineOfSight.WaitRound", cancellationToken: cancellationToken).ConfigureAwait(false);
                    return TacticResult.Handled;
                }

                if (!hit)
                    _noneCame = (player.Position, nearest, now);
            }

            Log($"Round the wall to {name}: {crowd.Count + 1} monsters where the way leads ({ahead}); not walking into them.");
            return TacticResult.End("no shot");
        }

        await Steps.MarkAsync($"round the wall to {session.Said}", cancellationToken).ConfigureAwait(false);
        // (Stage 29 of the architecture's migration: IMovement.Move, the straight run first, then a quick teleport along the
        // path when it has a landing past the walk's spot.)
        // (By teleport only to where none of them is near: eighteen steps round a wall ended 2 off one Infel with four more within 10, 86 % to 43 % of the character's
        // life; run4250 12:09:25, 27 December 2026.)
        var hop = path.Take(Math.Min(_teleportHop, path.Count)).Skip(4).LastOrDefault(p => grid.IsWalkable(p) && !_monsters.Enemies(p, ClearOfThem).Any());
        if ((await _movement.MoveAsync(new MoveRequest(path[Math.Min(4, path.Count - 1)])
                { CastTo = hop, Cast = hop != default, OnFootFirst = OnFootFirst(player, path.Count), Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false)) == MobilityKind.Blink)
            Log($"Teleported round the wall to {name}, to {hop}.");
        return TacticResult.Handled;
    }
}
