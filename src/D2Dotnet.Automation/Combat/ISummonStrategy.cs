using System.Collections.Immutable;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/roles-and-registration.md): the summons kept up (a Necromancer's Clay Golem, a Druid's
// Grizzly, the Warlock's demons). New: nothing summoned before. ProfileSummons casts each of the profile's SummonSpecs at
// their side while fewer than its count stand, when no monster is within 15 of them, and before a boss whatever is near.
// Theirs are told by the monsters the skill brings (SummonSpec.Units) among the player summons (Monster.IsPet), which no
// target selector ever takes (Monster.IsEnemy leaves them out). Departures, and why: synchronous (stage 28's departure),
// so Maintain, not MaintainAsync, with the moment it is asked at; Wants beside it for the interjection's question.
// (Stage 62: MaintainAsync, as section 5.3 has it, with the moment it is asked at: the casts awaited, a token passed down.)
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>Keeps the profile's summons up and tells them apart.</summary>
/// <remarks>
/// Default <see cref="ProfileSummons"/>: the profile's summons, cast again while too few stand. Register one of
/// your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="ISummonStrategy"/></example>
public interface ISummonStrategy
{
    /// <summary>True when a summon is missing that the character can cast now, at <paramref name="moment"/>.</summary>
    bool Wants(MainPlayer player, BuffMoment moment);

    /// <summary>Casts the summons that are missing and can be cast now.</summary>
    Task MaintainAsync(BuffMoment moment, CancellationToken cancellationToken = default);

    /// <summary>True when <paramref name="monster"/> is one of their summons.</summary>
    bool IsOwn(Monster monster);
}

/// <summary>The profile's summons, cast at their side while fewer than their count stand.</summary>
public sealed class ProfileSummons : ISummonStrategy
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly IActivityReporter? _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;
    private CharacterProfile? _profile;

    /// <summary>Casts the summons of their profile through <paramref name="cast"/>.</summary>
    /// <param name="reader">Their summons standing.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="cast">The casts at their side.</param>
    /// <param name="reporter">The step on the panel (none: not shown).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their summons (the built-in profiles when none is given).</param>
    public ProfileSummons(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, SkillMana mana, SkillCast cast,
        IActivityReporter? reporter = null, ILogger? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        (_reader, _monsters, _player, _mana, _cast, _reporter) = (reader, monsters, player, mana, cast, reporter);
        _logger = logger ?? NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>No summon is cast while an enemy is this near them (subtiles), but before a boss.</summary>
    public const int QuietRadius = 15;

    /// <summary>How far from them a summon of theirs is counted (subtiles): one left further behind is not theirs to count.</summary>
    public const int CountRadius = 40;

    /// <summary>
    /// The summons of <paramref name="profile"/> due on <paramref name="player"/>, each with how many are missing: from
    /// their level, a skill the character has, out of town, fewer standing within <see cref="CountRadius"/> than the count, one the character
    /// can cast now (<paramref name="canCast"/>), and no enemy near (<paramref name="enemyNear"/>) but before a boss.
    /// </summary>
    public static IReadOnlyList<(SummonSpec Spec, int Missing)> Due(CharacterProfile profile, MainPlayer player, IEnumerable<Monster> monsters,
        bool enemyNear, BuffMoment moment, Func<SkillId, bool> canCast)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(canCast);
        if (profile.Summons.Count == 0 || player.Area.IsTown() && moment != BuffMoment.LeavingTown || enemyNear && moment != BuffMoment.BeforeBoss)
            return [];
        var standing = monsters.Where(m => m.IsPet && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= CountRadius).ToList();
        // (Stage 50: a summon with skills cast instead (the Warlock's demons) is the first of them the character has points in, given
        // back as that skill's spec.)
        return profile.Summons
            .Where(s => player.Level >= s.From)
            .Select(s => s.AsLearned(player)).OfType<SummonSpec>()
            .Select(s => (Spec: s, Missing: s.Count - standing.Count(m => s.Units.Contains(m.Class))))
            .Where(s => s.Missing > 0 && canCast(s.Spec.Skill))
            .ToList();
    }

    /// <summary>Whether the game lets a skill be cast in a town (<see cref="D2Dotnet.Data.SkillTrait.InTown"/>); null: none is called there.</summary>
    public Func<SkillId, bool>? CastInTown { get; init; }

    /// <summary>The mana (percent) calling companions in town leaves them: they step out among monsters next.</summary>
    public const int ManaLeftInTown = 50;

    /// <summary>The time, for how long one left behind is taken for coming after them; null: it counts as gone at once.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>From how far off (subtiles) a summon that is not read any more was left behind, not killed: about the edge of the window.</summary>
    public const int LeftBehind = 25;

    /// <summary>
    /// How long one left behind is taken for coming: a cap, for one that cannot (shut in behind a door). The game brings a pet to its
    /// owner by itself, on foot and from too far off by a jump, and says nowhere when.
    /// </summary>
    public static TimeSpan ComesWithin { get; } = TimeSpan.FromSeconds(20);

    private readonly Dictionary<UnitId, (MonsterId Class, AreaId Area, double Away, DateTimeOffset At)> _seen = [];

    /// <summary>
    /// How many of <paramref name="spec"/>'s units are alive but behind them, on the way back: read beyond <see cref="CountRadius"/>, or read
    /// no more since they were last seen alive at least <see cref="LeftBehind"/> away, within <see cref="ComesWithin"/>.
    /// </summary>
    // (A Clay Golem walks slower than the character runs. Osmund cast theirs again three times in 13 s with the old one alive on the
    // screen's edge, 15 of their 55 mana each time, and met the packs without; run3895 08:04:18-08:04:31, 23 December 2026.)
    private int Behind(SummonSpec spec, MainPlayer player, IReadOnlyList<Monster> monsters)
    {
        if (Time?.GetUtcNow() is not { } now)
            return 0;
        foreach (var pet in monsters.Where(m => m.IsPet))
        {
            if (pet.GetStat(StatId.Life) > 0)
                _seen[pet.Id] = (pet.Class, player.Area, pet.Position.DistanceTo(player.Position), now);
            else
                _seen.Remove(pet.Id);
        }

        foreach (var gone in _seen.Where(s => s.Value.Area != player.Area || now - s.Value.At > ComesWithin).Select(s => s.Key).ToList())
            _seen.Remove(gone);
        var read = monsters.Select(m => m.Id).ToHashSet();
        return _seen.Count(s => spec.Units.Contains(s.Value.Class) && (read.Contains(s.Key) ? s.Value.Away > CountRadius : s.Value.Away >= LeftBehind));
    }

    // What is due now, less those on their way back (all of them at their side before a boss).
    private List<(SummonSpec Spec, int Missing)> DueNow(CharacterProfile profile, MainPlayer player, BuffMoment moment)
    {
        var monsters = _reader.ReadMonsters();
        var behind = profile.Summons.ToDictionary(s => s, s => Behind(s, player, monsters));
        return [.. Due(profile, player, monsters, _monsters.Enemies(player.Position, QuietRadius).Any(), moment, s => CanCastNow(player, s))
            // (The game lets one stand for each level the skill works at, up to the count: skills.txt's petmax, "min(lvl,par3)" of the wolves.)
            .Select(d => d with { Missing = d.Missing - Math.Max(0, d.Spec.Count - Math.Max(1, _mana.LevelOf(player, d.Spec.Skill))) - (moment == BuffMoment.BeforeBoss ? 0 : behind.Where(b => b.Key.Units.SequenceEqual(d.Spec.Units)).Sum(b => b.Value)) })
            .Where(d => d.Missing > 0)];
    }

    /// <summary>The ground about the character, so that a summon is put on floor (null: always at the same side of the character).</summary>
    public Func<MapGrid>? Grid { get; init; }

    // Two steps off, towards the bottom of the screen first and round the character from there: the first with floor all about it, else the
    // first that is floor. (By the edge of the ice in the Crystalline Passage the one fixed spot was over the edge: Oak Sage and the
    // Grizzly cast five times each in 8 s, and neither came; run4087 12:22:10-12:22:18, 25 December 2026.)
    private static readonly ImmutableArray<Point> Beside = [new(2, 2), new(3, 0), new(0, 3), new(2, -2), new(-2, 2), new(-3, 0), new(0, -3), new(-2, -2)];

    internal static Point SpotBeside(MapGrid? grid, Point at)
    {
        var spots = Beside.Select(b => new Point(at.X + b.X, at.Y + b.Y)).ToList();
        if (grid is null)
            return spots[0];
        bool Floor(Point p) => grid.IsWalkable(p) && grid.IsLineClear(at, p);
        bool Room(Point p) => Beside.All(b => grid.IsWalkable(new Point(p.X + Math.Sign(b.X), p.Y + Math.Sign(b.Y))));
        return spots.Where(p => Floor(p) && Room(p)).Concat(spots.Where(Floor)).Append(at).First();
    }

    private bool CanCastNow(MainPlayer player, SkillId skill) => _mana.CanCast(player, skill, false) && _cast.CanSelect(player, skill)
        && (!player.Area.IsTown() || CastInTown?.Invoke(skill) == true
            && (player.ManaPercent ?? 0) - _mana.ManaCostOf(player, skill) * 100 / Math.Max(1, player.GetStat(StatId.MaxMana) ?? 1) >= ManaLeftInTown);

    /// <inheritdoc/>
    public bool Wants(MainPlayer player, BuffMoment moment)
    {
        ArgumentNullException.ThrowIfNull(player);
        var profile = _profile = _profiles.For(player);
        return profile.Summons.Count > 0
               && DueNow(profile, player, moment).Count > 0;
    }

    /// <inheritdoc/>
    public async Task MaintainAsync(BuffMoment moment, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        var profile = _profile = _profiles.For(player);
        if (profile.Summons.Count == 0)
            return;
        foreach (var (spec, missing) in DueNow(profile, player, moment))
        {
            var name = SkillWords.Of(spec.Skill);
            var done = 0;
            await Steps.StepAsync($"casting {name}", async ct =>
            {
                for (var n = 0; n < missing; n++)
                {
                    var me = _player.Player();
                    // (A pack of eight takes seconds to call: not on while something comes.)
                    if (n > 0 && moment != BuffMoment.BeforeBoss && _monsters.Enemies(me.Position, QuietRadius).Any())
                        break;
                    if (!CanCastNow(me, spec.Skill) || !await _cast.AtSpotAsync(me, SpotBeside(Grid?.Invoke(), me.Position), spec.Skill, "ProfileSummons.Maintain", ct).ConfigureAwait(false))
                        break;
                    done++;
                }
            }, moment == BuffMoment.BeforeBoss ? $"their {name} is down, and a boss is next" : $"their {name} is down", cancellationToken).ConfigureAwait(false);

            // (Its mana or its key gone meanwhile: nothing was cast.)
            if (done > 0)
                CombatLog.Line(_logger, $"{name} cast {(done > 1 ? $"{done} times " : "")}({missing} missing{(moment switch { BuffMoment.BeforeBoss => ", before the boss", BuffMoment.LeavingTown => ", before leaving town", _ => "" })}).");
        }
    }

    /// <inheritdoc/>
    public bool IsOwn(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var profile = _profile ??= _profiles.For(_player.Player());
        return monster.IsPet && profile.Summons.Any(s => s.Units.Contains(monster.Class));
    }
}
