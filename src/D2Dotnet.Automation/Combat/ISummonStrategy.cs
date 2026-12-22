using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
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
        if (profile.Summons.Count == 0 || player.Area.IsTown() || enemyNear && moment != BuffMoment.BeforeBoss)
            return [];
        var standing = monsters.Where(m => m.IsPet && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= CountRadius).ToList();
        // (Stage 50: a summon with skills cast instead (the Warlock's demons) is the first of them the character has points in, given
        // back as that skill's spec.)
        static bool Has(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var points) && points.Level > 0;
        return profile.Summons
            .Where(s => player.Level >= s.From)
            .Select(s => s.OrElse.Count == 0 ? s
                : s.AllSkills.Where(k => Has(player, k)).Select(k => (SkillId?)k).FirstOrDefault() is { } best ? s with { Skill = best, OrElse = [] } : s)
            .Where(s => Has(player, s.Skill))
            .Select(s => (Spec: s, Missing: s.Count - standing.Count(m => s.Units.Contains(m.Class))))
            .Where(s => s.Missing > 0 && canCast(s.Spec.Skill))
            .ToList();
    }

    private bool CanCastNow(MainPlayer player, SkillId skill) => _mana.CanCast(player, skill, false) && _cast.CanSelect(player, skill);

    /// <inheritdoc/>
    public bool Wants(MainPlayer player, BuffMoment moment)
    {
        ArgumentNullException.ThrowIfNull(player);
        var profile = _profile = _profiles.For(player);
        return profile.Summons.Count > 0
               && Due(profile, player, _reader.ReadMonsters(), _monsters.Enemies(player.Position, QuietRadius).Any(), moment, s => CanCastNow(player, s)).Count > 0;
    }

    /// <inheritdoc/>
    public async Task MaintainAsync(BuffMoment moment, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        var profile = _profile = _profiles.For(player);
        if (profile.Summons.Count == 0)
            return;
        foreach (var (spec, missing) in Due(profile, player, _reader.ReadMonsters(), _monsters.Enemies(player.Position, QuietRadius).Any(), moment,
                     s => CanCastNow(player, s)))
        {
            var name = SkillWords.Of(spec.Skill);
            await Steps.StepAsync($"casting {name}", async ct =>
            {
                for (var n = 0; n < missing; n++)
                {
                    var me = _player.Player();
                    // At their side, a step towards where the character faces: two subtiles off.
                    if (!CanCastNow(me, spec.Skill) || !await _cast.AtSpotAsync(me, new Point(me.Position.X + 2, me.Position.Y + 2), spec.Skill, "ProfileSummons.Maintain", ct).ConfigureAwait(false))
                        break;
                }
            }, moment == BuffMoment.BeforeBoss ? $"their {name} is down, and a boss is next" : $"their {name} is down", cancellationToken).ConfigureAwait(false);

            CombatLog.Line(_logger, $"{name} cast ({missing} missing{(moment == BuffMoment.BeforeBoss ? ", before the boss" : "")}).");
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
