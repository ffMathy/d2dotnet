using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a trapper's attack (TrapPlacement): the traps missing at the spot by the
// target laid there, then the character waits nearby while they fight, the traps' hits counted as their attacks (the fight is not
// given up for "no shot" while they work). Only for a Trapper build; it comes before AttackTarget, which a trapper
// reaches only without a trap skill the character can lay.
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>A trapper lays their traps by the target and waits nearby.</summary>
public sealed class LayTraps : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;

    /// <summary>Lays traps through <paramref name="cast"/>.</summary>
    /// <param name="reader">Their traps standing.</param>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="cast">The casts at the spot.</param>
    /// <param name="clock">The wait while the traps fight.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their style and table (the built-in profiles when none is given).</param>
    public LayTraps(GameReader reader, SkillMana mana, SkillCast cast, IGameClock clock, IActivityReporter reporter, ILogger? logger = null,
        ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_reader, _mana, _cast, _clock, _reporter) = (reader, mana, cast, clock, reporter);
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The monsters round the character: once a crowd comes to arm's length between two traps, the rest wait for what the character does about it (none: all laid in one go).</summary>
    // (Five traps in one go, 0.3 s each, while three Infidels ran up: from 88 % to 27 % of Kessra's life in 2 s, the stun never asked, out of
    // the game; run4102 16:54:14-16:54:16, 25 December 2026.)
    public MonsterQueries? Monsters { get; init; }

    /// <summary>The character as they are now, whose mana tells whether the game took a round's first throws (null: only the traps that come to stand tell).</summary>
    public Func<MainPlayer>? Character { get; init; }

    // The spot the game took no throw at, from where and when: the next go down at the character's own feet, from where they still see what stands about.
    // (Beside a barred cage the map knows nothing of, with the Blood Clan at arm's length on its other side: 14 throws in 4 s, the mana full throughout and not a trap; 100 % to 54 % of
    // Kessra's life and home with none of eight dead; run4527 17:30:52-17:31:01, 30 December 2026.)
    private (Point From, Point Spot, DateTime At)? _refused;

    // How long and how near by a refusal holds: what stands between does so from a step aside too.
    private static readonly TimeSpan RefusedFor = TimeSpan.FromSeconds(5);
    private const int RefusedWithin = 3;

    // Their traps standing, for a test, whose world reads none (null: read from the game).
    internal Func<IReadOnlyList<Monster>>? Standing { get; init; }

    /// <inheritdoc/>
    public int Order => 1650;

    // The traps thrown lately, by when and where, counted until they stand (one call's moments of one fight; old ones drop).
    // (Count: how many of theirs stood within reach of the target once those landed: those standing before and those laid.)
    private readonly List<(DateTime At, UnitId For, Point Spot, int Count)> _thrown = [];

    // How long a thrown trap is counted before it stands: a cap on its landing, whose end is the unit read at the spot (the
    // throw's flight is short; a trap that never came is thrown again after it).
    private static readonly TimeSpan Landing = TimeSpan.FromSeconds(1);

    /// <summary>How long the character waits by their traps between looks (they fight; the fight's checks run between).</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(150);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var profile = _profiles.For(context.Player);
        if (profile.Style.Kind != CombatKind.Trapper)
            return TacticResult.Pass;
        var (player, target, session) = (context.Player, context.Target, context.Session);
        if (TrapOf(player, profile) is not { } trap)
            return TacticResult.Pass;
        // (Stage 49: as many as their style lays at a spot, the trap Assassin's two Wake of Fire traps.)
        var traps = Standing?.Invoke() ?? _reader.ReadTraps();
        var now = _clock.Time.GetUtcNow().UtcDateTime;
        if (!session.TrapsBarred && _thrown.Any(t => t.For == session.Id && now - t.At > Landing && TrapPlacement.NothingLanded(player.Position, t.Spot, context.Grid, traps)))
        {
            CombatLog.Line(_logger, $"No trap came to stand by {session.Name} {session.Id.Value}, past what cannot be walked on: laid on this side of it.");
            session.TrapsBarred = true;
        }
        // Nor any where the map has nothing in between: round to a clear line (LineOfSight), and let go of when none comes from there either. (Looked at right after they should stand:
        // later on they may have come and gone.)
        // (Round a wall's end in the Tower Cellar, a portal just opened there: 62 rounds at two champions of the Blood Clan in 60 s, not a trap and not a point of mana spent;
        // run4461 21:37:27-21:38:28, 29 December 2026.)
        else if (_thrown.Any(t => t.For == session.Id && now - t.At > Landing && now - t.At < 3 * Landing && TrapPlacement.NoneStands(t.Spot, traps)))
        {
            session.TrapsRefused++;
            CombatLog.Line(_logger, $"No trap came to stand by {session.Name} {session.Id.Value}, and nothing is seen between: {(session.TrapsRefused < Refused ? "round to a clearer line" : "left for now")}.");
            _thrown.RemoveAll(t => t.For == session.Id);
            if (session.TrapsRefused >= Refused)
                return TacticResult.End("no shot");
            session.TrapsInVain = (target.LifePercent ?? 100, now, true);
        }

        if ((TrapPlacement.Spot(player.Position, target.Position, context.Grid, profile.Style.CastRange, TrapPlacement.Reach(_reader.Database, trap), session.TrapsBarred)
                ?? (session.TrapsBarred ? null : TrapPlacement.Spot(player.Position, target.Position, context.Grid))) is not { } spot)
            return TacticResult.Pass;
        // One the traps' fire does nothing to, with an attack kept for such: that one's (AttackTarget).
        bool Hurt(Monster m) => HurtBy(player, m, trap);
        if (LeftToTheReserve(player, target, profile, trap))
            return await ForThoseAboutAsync(context, trap, traps, now, cancellationToken).ConfigureAwait(false);
        // (Where the target is nearest the traps, not one their fire does nothing to.)
        IReadOnlyList<Point> unhurt = Monsters is { } about
            ? [.. about.Enemies(target.Position, TrapPlacement.SpotRadius + TrapPlacement.FromTarget).Where(m => m.Id != target.Id && !Hurt(m)).Select(m => m.Position)] : [];
        var away = unhurt.Count == 0 ? null : TrapPlacement.AwayFromUnhurt(spot, player.Position, target.Position, context.Grid, profile.Style.CastRange, unhurt, session.TrapsBarred);
        spot = away ?? spot;
        if (_refused is { } refused && now - refused.At < RefusedFor && refused.From.DistanceTo(player.Position) <= RefusedWithin && refused.Spot.DistanceTo(spot) <= TrapPlacement.SpotRadius)
            spot = player.Position;
        // Those just thrown count too until they stand: a trap is a missile that lands before its unit is there, so the
        // read right after the cast found none and two more were thrown in the same second (run3820 21:57:54, 21 December
        // 2026: "2 laid by it; 0 of theirs standing before", twice at one Doom Knight).
        _thrown.RemoveAll(t => now - t.At > Landing);
        var reach = TrapPlacement.Reach(_reader.Database, trap);
        // (Those that shoot at one nearer them, whom they do nothing to, are not the target's: others are laid by it, in their place.)
        var inSight = TrapPlacement.Seeing(traps, target.Position, context.Grid);
        var seeing = TrapPlacement.ShootingAt(inSight, target, Monsters, player, trap, reach);
        var standing = seeing.Count(t => t.Position.DistanceTo(target.Position) <= Math.Max(TrapPlacement.SpotRadius, reach - TrapPlacement.FromTarget));
        // (Still in the air: those a throw by this spot expected standing, less those that stand now. Counted against those
        // standing before the throw, not against all: "1 laid; 3 of theirs standing before" twice in a second at one Arach,
        // the first not yet landed, as three stood before it, run3827 00:39:19, 22 December 2026.)
        var inFlight = _thrown.Where(t => t.Spot.DistanceTo(spot) <= TrapPlacement.SpotRadius).Select(t => t.Count - standing).DefaultIfEmpty(0).Max();
        var missing = Math.Max(0, TrapPlacement.Missing(trap, target.Position, seeing, profile.Style.Traps, reach) - Math.Max(0, inFlight));
        // All standing where they see it, and it loses no life: they shoot at whoever is nearest them, so one goes beside it, in the oldest's place.
        // (Five traps 16 to 19 off a Fallen, and Kessra stood by for 5 s at full mana while it lost nothing; 55 such waits, 170 s in four runs; run4416 09:58:51-09:58:57,
        // 29 December 2026.)
        var life = target.LifePercent ?? 100;
        session.TrapsUnhurt = missing == 0 && inFlight <= 0 && life >= session.TrapsUnhurt.Life ? (life, session.TrapsUnhurt.Looks + 1) : (life, 0);
        // (Whatever is laid meanwhile. One round a corner is walked to then: LineOfSight.)
        var vain = session.TrapsInVain;
        session.TrapsInVain = TrapPlacement.InVain(vain, life, standing > 0, now);
        if (session.TrapsInVain is { TooLong: true } && vain is not { TooLong: true })
            CombatLog.Line(_logger, $"The traps take nothing from {session.Name} {session.Id.Value} in {TrapPlacement.InVainAfter.TotalSeconds:F0} s: round to a clear line, if there is a wall between.");
        if (inFlight <= 0 && TrapPlacement.Blind(missing, standing, profile.Style.Traps, spot, traps, inSight))
        {
            // (Round to a clear line, or another that is in one: LineOfSight's, at the next look. In a clear line themselves, there is nothing more to try.)
            if (vain is { TooLong: true })
                return TacticResult.End("no shot");
            CombatLog.Line(_logger, $"The traps by {session.Name} {session.Id.Value} stand behind something and do not see it: no more laid there.");
            session.TrapsInVain = (life, now, true);
            return TacticResult.Handled;
        }

        // (All standing, in a clear line, and for nothing: all of them anew from another side, which then have as long.)
        if (session.TrapsInVain is { TooLong: true } && missing == 0 && inFlight <= 0 && context.Grid.IsLineClear(player.Position, target.Position)
            && TrapPlacement.Elsewhere(player.Position, target.Position, context.Grid, profile.Style.CastRange, reach, [.. seeing.Select(t => t.Position)], session.TrapsBarred) is { } elsewhere)
        {
            CombatLog.Line(_logger, $"The traps by {session.Name} {session.Id.Value} are laid again from another side, {elsewhere.DistanceTo(target.Position):F0} off it.");
            (spot, missing) = (elsewhere, Math.Clamp(profile.Style.Traps, 1, TrapPlacement.MaxTraps));
            session.TrapsInVain = (life, now, false);
        }

        if (TrapPlacement.OneBeside(session.TrapsUnhurt.Looks, spot, target.Position, seeing))
            missing = 1;
        // (And those that shoot at one beside it their fire does nothing to laid anew, where there is a spot for it.)
        if (session.TrapsUnhurt.Looks >= TrapPlacement.Unhurt && away is not null)
            missing = Math.Max(missing, TrapPlacement.Wasted(seeing, target.Position, unhurt));
        var name = SkillWords.Of(trap);
        // (Said once a stretch: four traps a step from a Sand Maggot of no lightning resistance did it nothing for 9 s, and why is not known; run4426 12:36:53-12:37:02, 29 December 2026.)
        if (session.TrapsUnhurt.Looks == TrapPlacement.Unhurt)
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value} at {target.Position} (mode {target.Mode}) loses nothing to their traps: "
                + string.Join("; ", seeing.Select(t => $"{t.Class} mode {t.Mode} at {t.Position}, {t.Position.DistanceTo(target.Position):F1} off it, nearest it "
                    + (Monsters?.Enemies(t.Position, reach).MinBy(m => m.Position.DistanceTo(t.Position)) is { } near ? $"{near.Class} {near.Id.Value} {near.Position.DistanceTo(t.Position):F1} off" : "nobody"))) + ".");
        // No more than their mana pays for: the game takes a cast without the mana as nothing, and the loop counted it laid.
        // (Kessra, 72 mana, "5 Lightning Sentry traps laid by it" at 20 each, then "4 laid; 1 of theirs standing": run3825
        // 23:59:54, 22 December 2026.)
        if (_mana.ManaCostOf(player, trap) is > 0 and var cost)
            missing = Math.Min(missing, (int)Math.Floor((player.GetStat(StatId.Mana) ?? 0) / cost));
        if (missing > 0)
        {
            await Steps.MarkAsync($"laying {name} traps by {session.Said}", cancellationToken).ConfigureAwait(false);
            var laid = await RoundAsync(player, spot, trap, missing, cancellationToken).ConfigureAwait(false);
            if (_refused is { } none && none.At >= now && spot != player.Position)
            {
                CombatLog.Line(_logger, $"The game takes no trap by {session.Name} {session.Id.Value}, {spot.DistanceTo(player.Position):F0} off: laid at their own feet.");
                return TacticResult.Handled;
            }

            // (Stage 49: none laid, the cast refused: the attack's own rules, not an attack counted for nothing, fight after
            // fight.)
            if (laid == 0)
                return TacticResult.Pass;
            // (All it expects standing once landed, those of earlier throws still in the air included: with only those standing
            // and its own, a second throw's 1 + 2 hid the first's 3 in the air, and 3, 2, 1, 1 and 1 were laid in one second at
            // one Urdar, run3829 00:56:53, 22 December 2026.)
            _thrown.Add((now, session.Id, spot, standing + Math.Max(0, inFlight) + laid));
            // (With theirs standing before and how far from the spot: whether they ran out or the spot moved on.)
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: {laid} {name} trap{(laid == 1 ? "" : "s")} laid by it; "
                + $"{traps.Count} of theirs standing before{(traps.Count > 0 ? $", at {string.Join(", ", traps.Take(5).Select(t => t.Position.DistanceTo(spot).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))} from the spot" : "")}; its reach {reach}, {standing} of theirs within it of {session.Said} ({string.Join(", ", traps.Take(5).Select(t => $"{t.Class} {t.Position.DistanceTo(target.Position):F0}"))}).");
        }
        else if (TrapPlacement.HasAttackBesides(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0
                     && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s)))
        {
            // (Stage 49: their traps all laid, an attack besides them thrown while they work, the trap Assassin's Fire Blast
            // beside their Wake of Fire: AttackTarget's, whose choice leaves the traps out.)
            return TacticResult.Pass;
        }
        else
        {
            await Steps.MarkAsync($"waiting by their {name} traps while they hit {session.Said}", cancellationToken).ConfigureAwait(false);
            await _clock.DelayAsync(Wait, "LayTraps", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        session.FirstCast ??= (_clock.Time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }

    private SkillId? TrapOf(MainPlayer player, CharacterProfile profile) => TrapPlacement.SkillFrom(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0
        && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s));

    private bool HurtBy(MainPlayer player, Monster m, SkillId trap) => Monsters is not { } known || TrapPlacement.Hurts(known, player, m, trap);

    private bool LeftToTheReserve(MainPlayer player, Monster target, CharacterProfile profile, SkillId trap) => Monsters is { } them && TrapPlacement.DoesNothingTo(them, player, target, trap)
        && profile.Skills.InReserve(s => player.Skills.TryGetValue(s, out var p) ? p.Learned : 0).Any(s => _mana.CanCast(player, s, false) && _cast.CanSelect(player, s));

    /// <summary>Whether the trap <paramref name="player"/> lays takes life off <paramref name="monster"/>; false for one who lays none.</summary>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster the traps are to hit.</param>
    public bool Hurts(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        return _profiles.For(player) is { Style.Kind: CombatKind.Trapper } profile && TrapOf(player, profile) is { } trap && HurtBy(player, monster, trap);
    }

    /// <summary>With a target the traps do nothing to: laid for those about it that they hurt (<see cref="TrapThoseAbout"/>); passes for any other target.</summary>
    internal ValueTask<TacticResult> ForOthersAsync(FightContext context, CancellationToken cancellationToken)
    {
        var (player, profile) = (context.Player, _profiles.For(context.Player));
        return profile.Style.Kind == CombatKind.Trapper && TrapOf(player, profile) is { } trap && LeftToTheReserve(player, context.Target, profile, trap)
            ? ForThoseAboutAsync(context, trap, Standing?.Invoke() ?? _reader.ReadTraps(), _clock.Time.GetUtcNow().UtcDateTime, cancellationToken) : new(TacticResult.Pass);
    }

    // The rounds the game takes nothing of, before the one they are for is left.
    private const int Refused = 2;

    // How often in one fight with a monster the traps do nothing to they are laid for the others: those walk off, and the monster is fought too.
    private const int ForOthers = 3;

    // The target is one the traps do nothing to, others about it are not: with no trap at work on any of them, the traps go down for the nearest first.
    // (Six seconds among thirteen at Travincal, not a trap laid, as the one fought was a Temple Guard, immune to lightning: 94 % to 36 % of Kessra's life and out of the game;
    // run4457 20:31:33-20:31:39, 29 December 2026.)
    private async ValueTask<TacticResult> ForThoseAboutAsync(FightContext context, SkillId trap, IReadOnlyList<Monster> traps, DateTime now,
        CancellationToken cancellationToken)
    {
        var (player, session, style) = (context.Player, context.Session, _profiles.For(context.Player).Style);
        var reach = TrapPlacement.Reach(_reader.Database, trap);
        if (session.TrapsForOthers >= ForOthers || _thrown.Any(t => now - t.At <= Landing))
            return TacticResult.Pass;
        var others = Monsters!.Enemies(player.Position, style.CastRange + TrapPlacement.SpotRadius).Where(m => m.Id != context.Target.Id && HurtBy(player, m, trap))
            .OrderBy(m => m.Position.DistanceTo(player.Position)).ToList();
        if (others.Count == 0 || others.Any(m => TrapPlacement.Seeing(traps, m.Position, context.Grid).Any(t => t.Position.DistanceTo(m.Position) <= reach))
            || TrapPlacement.Spot(player.Position, others[0].Position, context.Grid, style.CastRange, reach) is not { } spot)
            return TacticResult.Pass;
        await Steps.MarkAsync($"laying {SkillWords.Of(trap)} traps for those about {session.Said}", cancellationToken).ConfigureAwait(false);
        var count = Math.Clamp(style.Traps, 1, TrapPlacement.MaxTraps);
        if (_mana.ManaCostOf(player, trap) is > 0 and var cost)
            count = Math.Min(count, (int)Math.Floor((player.GetStat(StatId.Mana) ?? 0) / cost));
        var laid = await RoundAsync(player, spot, trap, count, cancellationToken).ConfigureAwait(false);
        if (laid == 0)
            return TacticResult.Pass;
        session.TrapsForOthers++;
        _thrown.Add((now, others[0].Id, spot, laid));
        CombatLog.Line(_logger, $"{session.Name} {session.Id.Value} is not hurt by their traps: {laid} laid for the {others.Count} about it that are, by {others[0].Class} {others[0].Id.Value}.");
        session.FirstCast ??= (_clock.Time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }

    /// <summary>Whether fire or a storm is on them where they stand (null: never looked at): a round of traps is broken off when it comes, for the step out of it.</summary>
    public Func<bool>? InFire { get; init; }

    // Up to so many traps thrown at a spot, one after another: broken off when monsters hem the character in or fire comes on them, unless it was so before the first (the tactics
    // before this one had their say then). How many were thrown.
    // (Five laid in a Venom Lord's fire, 4.0 s in it and 87 % to 68 % of Kessra's life; run4466 22:31:41-22:31:45, 29 December 2026. Of 72 fires in the runs of that day 11 held them for more
    // than 1.5 s.)
    private async ValueTask<int> RoundAsync(MainPlayer player, Point spot, SkillId trap, int count, CancellationToken cancellationToken)
    {
        // (And one that strikes hard, near before the first and at arm's length since: five laid in 2.3 s as a unique Urdar walked up from 5 off, 100 % to 53 % of Kessra's life,
        // twice; run4507 09:07:58 and 09:08:20, 30 December 2026.)
        bool Struck() => Monsters is { } monsters && ThrowTheStrongBack.Strong(monsters, player) is not null;
        var (laid, leaderClose, struck, hemmedIn, inFire) = (0, LeaderClose(player), Struck(), HemmedIn(player), InFire?.Invoke() == true);
        // (Nor with one there that strikes hard and is walked away from, whether it was there before the first or not: a step back costs less than its blow. Four laid in two seconds as two
        // champion Blunderbores, slower than the character, walked up: 100 % to 67 %, stunned, and to 24 % of Kessra's life; run4517 14:40:48-14:40:51, 30 December 2026.)
        bool Slow() => Monsters is { } monsters && monsters.AtArmsLengthWithin(player.Position, player.CastingFrames / 25.0)
            .Any(m => monsters.StrikesHard(player, m) && !monsters.KeepsUp(m, player) && !monsters.CatchesSlowed(m, player) && !monsters.AllHeld([m], player.Position));
        var cost = _mana.ManaCostOf(player, trap);
        var sign = cost > 0 && Character is { } character ? new CastSign(character(), cost, cools: false) : null;
        var went = false;
        while (laid < count && (laid == 0 || !Slow() && (leaderClose || !LeaderClose(player)) && (struck || !Struck()) && (hemmedIn || !HemmedIn(player)) && (inFire || InFire?.Invoke() != true))
            && await _cast.AtSpotAsync(player, spot, trap, "LayTraps", cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            laid++;
            went |= sign?.Went(Character!()) != false;
            // (By the second the first is over: its cost is off the mana, or the game took neither.)
            if (laid == 2 && !went)
            {
                _refused = (player.Position, spot, _clock.Time.GetUtcNow().UtcDateTime);
                break;
            }
        }

        return laid;
    }

    // (Or one leader alone, whom no stun holds. A lightning enchanted, extra strong Blood Lord ran up while four traps were laid: 92 % of Kessra's life to
    // 49 % in 2 s; run4105 17:29:54, 25 December 2026. Its guards coming up after it break the round off too: the stun is for them.)
    private bool LeaderClose(MainPlayer player) => Monsters?.Enemies(player.Position, StunTheCrowd.Close).Any(Engagement.IsPrize) == true;

    private bool HemmedIn(MainPlayer player) =>
        Monsters is { } monsters && StunTheCrowd.HemsIn(StunTheCrowd.AtArmsLength(monsters, player.Position, StateId.Stunned), monsters, player);
}
