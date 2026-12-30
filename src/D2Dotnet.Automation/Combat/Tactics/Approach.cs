using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the walk closer, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the walk and the teleport were the seam's (Bot.MoveTo and TeleportTo),
// the cast range RangedPositioning's, the teleport's hop the planner's options. Stage 41: the hop towards it is a blink of
// the movement's (IMovement.Can(Blink), then Move with only a blink), no longer a Teleport asked of the seam by name.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>Too far for a bolt to reach: closer, to casting range, never into a crowd; given up after two walks that did not move them.</summary>
public sealed class Approach : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IStraightWalk _walk;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly int _teleportHop;
    private readonly ILogger _logger;

    /// <summary>Walks closer through <paramref name="walk"/>.</summary>
    /// <param name="monsters">The enemies where the walk leads.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="walk">The walk.</param>
    /// <param name="movement">The blink towards it (a teleport) when two walks did not move them.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="teleportHop">How far one teleport goes along a path, in steps (the planner's <c>TeleportOptions.Hop</c>).</param>
    /// <param name="logger">The log lines.</param>
    public Approach(MonsterQueries monsters, HeartbeatPlayer player, IStraightWalk walk, IMovement movement, IActivityReporter reporter, int teleportHop,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _player, _walk, _movement, _reporter, _teleportHop) = (monsters, player, walk, movement, reporter, teleportHop);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1200;

    /// <summary>Which come at them by themselves: those are let come (null: each is walked to).</summary>
    public MonsterMotionTracker? Motion { get; init; }

    /// <summary>The targets the fight has given up, never left for (null: none known).</summary>
    public TargetBlacklist? Blacklist { get; init; }

    /// <summary>The moment one that comes is waited for (with <see cref="Motion"/>).</summary>
    public IGameClock? Clock { get; init; }

    /// <summary>
    /// Where the character shoots from when the way closer leads into a crowd: a spot in range, clear of the others, gone to (by
    /// teleport where the character can) instead of giving the target up. Null: the target is given up.
    /// </summary>
    public IPositioning? Positioning { get; init; }

    /// <summary>
    /// The ground a fight holds (the moat's far side): while held, the character is not walked closer, and casts from where the character
    /// stands. Null: never held.
    /// </summary>
    public HeldGround? Ground { get; init; }

    /// <summary>
    /// Their build, whose style says whether a crowd on the way is to be kept out of (one who fights from range) or is the
    /// fight itself (one who fights at arm's length): null, kept out of always.
    /// </summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <summary>Which of them shoot: a few that only shoot are walked up to, not kept out of as a crowd (null: not known).</summary>
    public Shooters? Shooters { get; init; }

    /// <summary>Whether a hop is dear for the character (<see cref="SkillMana.IsDearHop"/>): the way into range is walked then. Null: never.</summary>
    public Func<MainPlayer, bool>? HopIsDear { get; init; }

    /// <summary>What picks the next monster: one it passes over for now is not left for (null: not asked).</summary>
    public SummonersFirstSelector? Selector { get; init; }

    /// <summary>
    /// How far their shots fly: one the way closer to leads into a crowd is shot at from where the character stands when a shot flies that far
    /// past nothing. Null: it is given up.
    /// </summary>
    public CastReach? Shots { get; init; }

    // Above this much life (percent) one who casts from close by walks in to those the mercenary or a summon holds.
    internal const int WalksInAbove = 50;

    // Above this much life (percent), and with no more than this much of it lost in the last seconds, one who casts from close by walks in among ordinary monsters nobody holds too.
    private const int WalksInWellAbove = 80;
    private const int LittleLost = 10;
    private static readonly TimeSpan LostLately = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Whether the character goes in among <paramref name="others"/>, their skill cast from close by: companions hold them all, or they are ordinary ones, or companions hold most
    /// of them, and the character is well, by what they have really taken of them, not by how many they are.
    /// </summary>
    // (Blood Raven in Hell among the dead the boss raises: "not walking into them" 60 times in 50 s and three waits of 2.5 s for ones that did not come, with full mana and never under 89 %
    // life; five Tornados at the boss, 83 % of its life left, run4312 05:28:46-05:29:36, 28 December 2026. A wind Druid is played from within the pack, Hurricane and the
    // Tornados round them: gamerguides.com and diablobytes.com, Wind Druid.)
    internal static bool GoesIn(MainPlayer player, int reach, IReadOnlyList<Monster> others, MonsterQueries monsters, Survival.VitalsHistory? vitals, DateTime now) =>
        CastReach.FromCloseBy(reach) && player.LifePercent is { } life && life > WalksInAbove
        && (monsters.AllHeld(others, player.Position)
            || LosesLittle(life, vitals, now) && !others.Any(monsters.ExplodesOnDeath) && (others.All(m => m.Type is MonsterType.Normal or MonsterType.Minion) || monsters.MostHeld(others, player.Position)));

    /// <summary>
    /// Whether the character fights on beside the companion who holds most of <paramref name="round"/>, champions and uniques among them too: their skill is cast from close by, and
    /// they are well and lose little.
    /// </summary>
    // (Stormtree's pack in Hell's Flayer Jungle: at 97 % life Thornwyn stepped back 6 to 12 steps four times and gave up five targets, "not walking into them", four Tornados in 12 s,
    // while six Thrashers killed the mercenary; then they all came at the character, 97 % to 58 %, and the game was left; run4346 13:11:54-13:12:15, 28 December 2026.)
    internal static bool FightsBeside(MainPlayer player, int reach, IReadOnlyCollection<Monster> round, MonsterQueries monsters, Survival.VitalsHistory? vitals, DateTime now) =>
        CastReach.FromCloseBy(reach) && player.LifePercent is { } life && LosesLittle(life, vitals, now) && !round.Any(monsters.ExplodesOnDeath)
        && monsters.MostHeld(round, player.Position);

    // (Never in among those that blow up as they die, whatever the life so far says: one Undead Soul Killer 4 off took 701 of Thornwyn's 1,646 at once, 83 % to 37 %,
    // in Hell's Sewers; run4346 13:23:21, 28 December 2026.)

    private static bool LosesLittle(int life, Survival.VitalsHistory? vitals, DateTime now) =>
        vitals is not null && life > WalksInWellAbove && vitals.HighestWithin(now, LostLately, life) - life <= LittleLost;

    private bool GoesIn(MainPlayer player, int reach, IReadOnlyList<Monster> others) =>
        GoesIn(player, reach, others, _monsters, Vitals, Clock?.Time.GetUtcNow().UtcDateTime ?? default);

    /// <summary>What the character's life did lately: by it one who casts from close by walks in among a pack (null: only among those a companion holds).</summary>
    public Survival.VitalsHistory? Vitals { get; init; }

    /// <summary>Whether one that raises the others is walked to all the same (<see cref="RaiserReach.WalksTo"/>); null: never.</summary>
    public RaiserReach? Raisers { get; init; }

    private UnitId? _raiser;

    private bool ToARaiser(MainPlayer player, Monster monster, Maps.MapGrid grid)
    {
        if (Raisers?.WalksTo(player, monster, grid) != true)
            return false;
        if (_raiser != monster.Id)
            Log($"To {monster.Class} {monster.Id.Value} on foot, {player.Position.DistanceTo(monster.Position):F0} off: it raises what the character kills.");
        _raiser = monster.Id;
        return true;
    }

    // From so near the spot to stand on is walked to straight, in subtiles.
    private const double StraightToTheSpot = 10;

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        var castRange = context.Reach;
        // Too far for a bolt to reach (summoners are gone for from further than the fight range, and an aim off
        // the screen is pulled in): walk closer first.
        // (To the edge of a boss's body, not its middle: a step closer is four at least. Kited to 15 to 15.6 from Diablo with a Firestorm that flies
        // 15, the character walked four steps back at them each time, 19 times in one fight, and the last time into their lightning, 80 %
        // to 38 %; run3879 22:22:59 and run3880 22:38:11, 22 December 2026. Not for a swing, whose reach counts the body already.)
        // (Nor for a build that casts from close by: 17 Tornados from 9 off, 1.5 past their range, took 2 % of Mephisto's life in 13 s; run4086
        // 11:37:55-11:38:06, 25 December 2026.)
        var body = CastReach.FromCloseBy(castRange) || Profiles?.For(player).Style.FightsFromAfar == false ? 0 : HalfOf(monster);
        if (player.Position.DistanceTo(monster.Position) > castRange + body
            && grid.FindPath(player.Position, monster.Position) is { Count: > 1 } nearer)
        {
            // The ground held (HeldGround): no step towards it, the cast goes from here (a Fire Ball flies further than the
            // range a walk closer is measured by). (Mephisto across the moat, 23 off: walked round to them, into the Blood
            // Lords, dead; Durance of Hate, 18 December 2026.)
            if (Ground is not null && !Ground.Allows(nearer[Math.Min(nearer.Count - 1, 6)]))
                return TacticResult.Pass;

            // Across what cannot be walked (lava, water), a shot flying there: from here, not by the long way round to it. (Lord De Seis's platform, 21 off over the lava and 66
            // steps on foot: run4066, 25 December 2026.)
            if (Shots is { } flies && player.Position.DistanceTo(monster.Position) is var off && nearer.Count > 2 * off && flies.Flight(player, monster) >= off
                && RaiserReach.GapBetween(grid, monster.Position, player.Position)
                && grid.IsLineClear(player.Position, monster.Position, RangedPositioning.MissileHalfWidth, flies.StoppedBy(player, monster))
                && MonsterQueries.InTheWay(player.Position, monster, _monsters.Enemies(player.Position, (int)off + 5)) is null)
                return TacticResult.Pass;

            // One on its way to them is in range in a moment: every step towards it is taken off the time the character has to shoot it.
            // (Dolls running at 19.5 a second were walked to, and blew up beside them: Durance of Hate, 2026-12-14.)
            // (A fifth of a second of it at the most for one who swings: they are to meet anyway, sooner with both walking, and one that circles never
            // comes. A Ghost was let come 41 times in four seconds and given up without a swing, a Devilkin the same, run3945 19:40:03 and 19:40:18,
            // 23 December 2026; at a second of it, 12.6 s of one tomb were stood waiting, up to 1.8 s at a time, run3955 21:43-21:44.)
            // (Nor towards one that stands behind a pack running at them: 33 steps clear of six cursing, shooting monsters after a hop, the
            // character went back 24 of them for the Oblivion Knight behind, met the six half way and lost 77 a second; run4001
            // 13:10:53-13:10:55, 24 December 2026.)
            var pack = PackComing(player, monster, session);
            // (Nor is one that shoots let come: it stops where it shoots from. "Letting Misshapen come into range" for 5 of 16 s in their lightning,
            // run4316 06:08:14-06:08:31, 28 December 2026.)
            if (Clock is not null && ((Motion?.ComesCloser(monster, player.Position) == true && !Shoots(monster, player)
                    && session.LetComeFrames < (Profiles?.For(player).Style.FightsFromAfar == false ? GameFrames.PerSecond / 5 : OneLetCome))
                || pack && session.LetComeFrames < (GoesIn(player, castRange, []) ? OneLetCome : PackLetCome) && !_monsters.Enemies(player.Position, castRange).Any()))
            {
                // Shot at meanwhile when the shot gets there and the mana is not short: a wind Druid, whose Tornado is cast from within 8, let the High
                // Council come for 26 s with three casts and nearly all their mana, the mercenary killed 10 to 15 off (run4081
                // 11:02:58-11:03:20, 25 December 2026).
                if (player.ManaPercent >= ManaToSpare && (Shots?.GetsTo(player, monster, grid, _monsters) == true || Shots?.TrapsGetTo(player, monster, grid) == true))
                    return TacticResult.Pass;

                // (By the clock, not by looks: twelve looks were to be half a second and took 2.5, some 200 ms each, 16 times in twenty minutes of Hell's Jail; run4389 23:37:24-23:37:30,
                // 28 December 2026.)
                var looked = Clock.Time.GetUtcNow();
                session.LetComeFrames += session.LastLetCome is { } last && looked - last < TimeSpan.FromSeconds(1) ? Math.Max(1, (int)((looked - last).TotalSeconds * GameFrames.PerSecond)) : 1;
                session.LastLetCome = looked;
                await Steps.MarkAsync($"letting {session.Said} come into range", cancellationToken).ConfigureAwait(false);
                // (A frame of the game, and the fight looks again.)
                await Clock.DelayAsync(GameFrames.One, "Approach.LetItCome", cancellationToken).ConfigureAwait(false);
                return TacticResult.Handled;
            }

            // Not a step towards one out of range while another the character can hurt is in range with a line to it: that one is fought
            // first, the fight picks again. (Travincal, 17 December 2026, 19:45:42-47: four seconds walking at a Council
            // member out of range, not a cast, while the Zealots came up, 96% to 51%.)
            // (For one who swings, "in range" is what a step or two reaches: their weapon's own reach found none of a pack 4 to 6
            // off, and they walked after a Dark Shaman that kept away, 12 s and one kill, while the pack about them killed theirs
            // mercenary and drove them out of the Catacombs at 59%, run3667 21:48:48-21:49:00, 19 December 2026.)
            if (AnotherTarget.Instead(_monsters, Blacklist, player, monster, grid, castRange,
                    pack ? 0 : AnotherTarget.RankOutOfReach(session.KillFirst, player, Profiles, _movement, AnotherTarget.CrowdInReach(_monsters, player, monster, castRange)), Selector) is { } inRange)
            {
                Log($"Not closer to {name} ({player.Position.DistanceTo(monster.Position):F0} away): {inRange.Class} is in range, {player.Position.DistanceTo(inRange.Position):F0} off; that one first.");
                session.Another = inRange;
                return TacticResult.End("another in range");
            }

            // One who has to stand just so walks to that spot at once (MoveIntoReach), not first at the target and then round it. (Diablo at 16 %
            // of their life, 1.8 s of two walks and not a hammer thrown before the lightning: run3966 00:25:29-31, 24 December 2026.)
            if (Profiles?.For(player).Style.Kind == CombatKind.Stationary && player.Position.DistanceTo(monster.Position) <= StraightToTheSpot)
                return TacticResult.Pass;

            // Nor to one that blows corpses up, when traps thrown towards it from here see it: every step closer is one in among its own dead.
            // (Nihlathak at 29 % life, walked closer to from 27 off over the bodies of their guards: one corpse took 57 % of Kessra's life in 113 ms, and the game was left;
            // run4525 17:07:42-17:07:47, 30 December 2026. Kept at a distance: maxroll.gg/d2/meta/nihlathak-farming-guide.)
            if (_monsters.BlowsUpCorpses(monster) > 0 && Shots?.TrapsGetTo(player, monster, grid) == true)
                return TacticResult.Pass;

            // Only as far as casting range: the first point of the path within it, at most 6 steps on.
            // (At least 4 steps: MoveTo counts 3 subtiles as there, so a nearer point would not move at all.)
            var stop = nearer.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.DistanceTo(monster.Position) <= castRange - 1).i;
            await Steps.MarkAsync($"closer to {session.Said}, still out of range", cancellationToken).ConfigureAwait(false);
            var before = player.Position;
            var closer = nearer[Math.Min(nearer.Count - 1, Math.Clamp(stop == 0 ? 6 : stop, 4, 6))];
            // (Further than one run: in one hop by who can and fights from afar, as LineOfSight round a wall.)
            if (stop > LineOfSight.OneRun && Profiles?.For(player).Style.FightsFromAfar != false && !CastReach.FromCloseBy(castRange) && _movement.Can(MobilityKind.Blink, new MoveContext(player)) && HopIsDear?.Invoke(player) != true
                && nearer[Math.Min(stop, _teleportHop)] is var landing && !_monsters.Enemies(landing, LineOfSight.ClearOfThem).Any()
                && await _movement.MoveAsync(new MoveRequest(landing) { Only = MobilityKind.Blink, Quick = true }, cancellationToken).ConfigureAwait(false) is not null)
            {
                Log($"Teleported closer to {name}, to {landing}, {landing.DistanceTo(monster.Position):F0} from it.");
                return TacticResult.Handled;
            }

            // Never closer into a crowd either (MonsterQueries.Crowding): the target is given up for the fight to come to them.
            // (Not for one who fights at arm's length: a crowd is where their blows land. A War Cry Barbarian gave up twenty
            // Devilkins and Bone Mages in the Barracks in a quarter of a minute, "not walking into them", while they stood
            // round them, cursed them and killed their mercenary, and they left the game at 52%, run3665 21:32:15-21:32:33. Hammers likewise:
            // four Cloud Stalkers given up in half a second, run3959 22:33:46.)
            // (Nor, for one down to their weapon, are one or two plain ones a crowd: it is what the character fights them with, one at a time.
            // Out of mana at 97 % life, one Hungry Dead beside the way kept Osmund from Blood Raven, "no shot" round after round and home
            // to town, though seven swings of the wand had just taken a tenth of the boss's life; run3894 07:53:10, 23 December 2026.)
            if (Profiles?.For(player).Style.FightsFromAfar != false && _monsters.Crowding(closer, id) is { Count: > 0 } others
                && !(castRange <= CastReach.Least && others.Count < Survival.DefaultSurvivalPolicy.DryAmongPack && others.All(m => m.Type == MonsterType.Normal))
                && Shooters?.ToWalkUpTo(monster, others, player.Area, castRange) != true
                && !GoesIn(player, castRange, others) && !ToARaiser(player, monster, grid))
            {
                // A trapper's traps shoot at it from as far towards it as the character throws them: nothing to walk for.
                if (Shots?.TrapsGetTo(player, monster, grid) == true)
                    return TacticResult.Pass;

                // A spot in range and clear of them instead, once a target: the High Council stood together behind the
                // hydras, every way closer led into them, and each was given up unshot, 70 s and not one killed, six times
                // over (Travincal, Hell, 17 December 2026).
                if (Positioning?.SpotToAttackFrom(player, monster, grid) is { } spot && spot != player.Position && !session.SpotTried
                    && (_movement.Can(MobilityKind.Blink, new MoveContext(player)) || ClearOnFoot(player.Position, spot, id, grid))
                    && (await _movement.MoveAsync(new MoveRequest(spot) { Quick = true }, cancellationToken: cancellationToken).ConfigureAwait(false)) is not null)
                {
                    session.SpotTried = true;
                    Log($"Closer to {name}: {others.Count} monsters by where the way leads ({closer}); to {spot} instead, {spot.DistanceTo(monster.Position):F0} from it and clear of them.");
                    return TacticResult.Handled;
                }

                // Nor given up while a shot flies there: the build's range is where an aim is still on the screen, and a Fire Ball goes on
                // past it. (Radament 22 off, one Burning Dead by the way to them: "no shot" twice with full life, then a fight with the
                // Burning Dead round Radament that emptied the belt; run4014 18:34:01, 24 December 2026.)
                if (Shots is { } shots && player.Position.DistanceTo(monster.Position) is var away && shots.GetsTo(player, monster, grid, _monsters))
                {
                    Log($"Not closer to {name}, {others.Count} monsters by where the way leads: shooting from here, {away:F0} off, as far as it flies.");
                    return TacticResult.Pass;
                }

                Log($"Closer to {name}: {others.Count} monsters by where the way leads ({closer}), {others.Count(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique)} of them unique or champion; not walking into them.");
                return TacticResult.End("no shot");
            }

            // (A step MoveTo counts as there already would not move them, and two of them gave the target up: the way is
            // shorter than the 4 steps above, the target 3 off. Four Specters in a row given up "3 away" and "4 away" by a
            // Barbarian among them, run3683 00:18:31. Then the attack's own step into reach takes it, the swing walking in with
            // the target hovered.)
            if (before.DistanceTo(closer) <= WalkMobility.ThereWithin)
                return TacticResult.Pass;

            await _walk.MoveToAsync(closer, cancellationToken: cancellationToken).ConfigureAwait(false);
            // Not a step nearer (twice): a teleport towards it, then the target given up. (Each try sent nothing: the character
            // stood 19 s by Baal Subject 1 with no input, and their Fallen killed them from 69%.)
            if (_player.Player().Position.DistanceTo(before) < 1 && ++session.ApproachFailures >= 2)
            {
                // One who swings: once, the swing walks in itself, the target hovered, and the game finds its own way round what
                // blocks the walk. (A Barbarian gave up Thrashers, Zakarumites, Doom Knights and Dark Lords 4 to 5 off, about
                // 20 times in a day, "Could not get closer", run3707-3709, 20 December 2026.)
                if (session.ApproachFailures == 2 && Profiles?.For(player).Style.Kind == CombatKind.Melee)
                {
                    Log($"The walk to {name} is blocked: swinging at it instead, the game walking in.");
                    return TacticResult.Pass;
                }

                if (session.ApproachFailures == 2 && _movement.Can(MobilityKind.Blink, new MoveContext(_player.Player()))
                    && nearer.Take(Math.Min(_teleportHop, nearer.Count)).Where(grid.IsWalkable)
                        .LastOrDefault(q => q.DistanceTo(monster.Position) >= 6) is { } hopTo && hopTo != default
                    && (await _movement.MoveAsync(new MoveRequest(hopTo) { Only = MobilityKind.Blink, Quick = true }, cancellationToken: cancellationToken).ConfigureAwait(false)) is not null)
                {
                    Log($"Could not walk closer to {name}: teleported to {hopTo}.");
                    return TacticResult.Handled;
                }

                Log($"Could not get closer to {name} ({_player.Player().Position.DistanceTo(monster.Position):F0} away): giving it up.");
                return TacticResult.End("no shot");
            }

            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }

    // How many of the game's frames a pack is let come in one fight at the most: what one 45 off runs in, at a Doom Knight's pace.
    // Their mana (percent) from which shots are spent at one still on its way, past the range the build casts from.
    private const int ManaToSpare = 50;

    // And one alone, by one who fights from afar: one that comes is in range by then, and one that runs to and fro never is. (A Carver let come
    // 39 times in four seconds and given up unshot; run4156 09:19:34-09:19:38, 26 December 2026.)
    private const int OneLetCome = GameFrames.PerSecond / 2;

    private const int PackLetCome = 5 * GameFrames.PerSecond;

    private bool Shoots(Monster monster, MainPlayer player) => Shooters?.Shoots(monster, player.Area) == true;

    // Whether two or more others run at one who fights from afar, the target being none that raises others (what it raises never ends).
    private bool PackComing(MainPlayer player, Monster target, FightSession session) =>
        Motion is { } motion && session.KillFirst <= 1 && Profiles?.For(player).Style.FightsFromAfar == true
        && _monsters.Enemies(player.Position, 45).Count(m => m.Id != target.Id && motion.ComesCloser(m, player.Position) && !Shoots(m, player)) >= 2;

    // Half a boss's body, in subtiles: monstats2's SizeX is 3 for the act bosses. None for the others: with one of them at the edge of
    // their range, another that is well in it goes first.
    private static double HalfOf(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique ? 1.5 : 0;

    // On foot neither the spot nor the way to it is in the crowd the straight way led into: no monster within 4 of a step, unless
    // the character stands nearer it already and the step is no closer.
    // (3 clear of them is all a spot is in Normal: walking to one the character came among six Doom Knights and two Venom Lords in
    // the Chaos Sanctuary, 93 % to 44 % in 2 s, the game left; run3876, 21:44:01 to 21:44:06, 22 December 2026.)
    private bool ClearOnFoot(Point me, Point spot, UnitId target, Maps.MapGrid grid)
    {
        if (_monsters.Crowding(spot, target).Count > 0 || ShortWalk.To(grid, me, spot, Math.Max(15, me.DistanceTo(spot))) is not { } way)
            return false;
        var others = _monsters.Enemies(me, 30).Where(m => m.Id != target).Select(m => m.Position).ToList();
        return way.Skip(1).All(p => others.All(m => p.DistanceTo(m) > Math.Min(4, me.DistanceTo(m) - 0.5)));
    }
}
