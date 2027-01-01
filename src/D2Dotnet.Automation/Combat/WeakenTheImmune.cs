using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The build's curse that takes resistance to plain force away (<see cref="ImmunityFallback.Curses"/>: Amplify Damage), kept on what none of the character's own
/// attacks hurts while the mercenary, or the blasts of the dead, kill it.
/// </summary>
// (Achmel's wave in Baal's throne room in Hell, six mummies immune to magic: a Bone Necromancer stood by for 19 s at a time, the curse on a key and never cast, the mercenary taking a few
// hundredths off them; run4616 17:47-17:54, 1 January 2027. "Wave 2 in the Throne of Destruction is the only obstacle for this build ... apply amplify damage to the wave":
// maxroll.gg/d2/guides/necromancer-leveling; the same for every magic immune, with Corpse Explosion: rankedboost.com/diablo-2/necromancer/builds/bone.)
public sealed class WeakenTheImmune
{
    private readonly GameDatabase _data;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private readonly Dictionary<SkillId, StateId?> _weakens = [];
    private readonly List<(UnitId Id, DateTimeOffset Until)> _last = [];

    /// <summary>Lays the curse through <paramref name="cast"/>.</summary>
    /// <param name="data">What a curse does, and for how long.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which curses the build has against what is immune to it.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public WeakenTheImmune(GameDatabase data, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_data, _mana, _cast, _profiles, _time, _steps) = (data, mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>How far the character casts; null: as far as the build's range.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>Lays the curse on the first of <paramref name="immune"/> within reach that it does not lie on; true when it was cast.</summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="immune">What their own attacks do not hurt, the one wanted dead first ahead.</param>
    /// <param name="cancellationToken">Ends it early.</param>
    public async Task<bool> CastAsync(MainPlayer player, IEnumerable<Monster> immune, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(immune);
        var profile = _profiles.For(player);
        foreach (var curse in profile.Immunity.Curses ?? [])
        {
            if (!player.Skills.TryGetValue(curse, out var points) || points.Learned == 0 || Weakens(curse) is not { } state || !_mana.CanCast(player, curse) || !_cast.CanSelect(player, curse))
                continue;
            var now = _time.GetUtcNow();
            _last.RemoveAll(l => now >= l.Until);
            var reach = Reach?.For(player) ?? profile.Style.CastRange;
            if (immune.FirstOrDefault(m => !m.States.Contains(state) && _last.All(l => l.Id != m.Id) && player.Position.DistanceTo(m.Position) <= reach) is not { } target)
                return false;
            var name = SkillWords.Of(curse);
            await _steps.MarkAsync($"cursing the {target.Class}, which their own skills cannot hurt, with {name}", cancellationToken).ConfigureAwait(false);
            if (!await _cast.AtUnitAsync(player, target, curse, "WeakenTheImmune", cancellationToken).ConfigureAwait(false))
                return false;
            // (One that takes no curse is not cast at again before the curse would have run out.)
            if (_data.SkillLengths.Of(curse, SkillLevels.Total(_data, player, curse), s => player.Skills.TryGetValue(s, out var fed) ? fed.Learned : 0) is { } lasts)
                _last.Add((target.Id, now + lasts));
            CombatLog.Line(_logger, $"{name} cast on {target.Class} at {target.LifePercent}% of its life, immune to their own skills (states on it before: [{string.Join(", ", target.States)}]).");
            return true;
        }

        return false;
    }

    // The state a curse leaves on a monster when it takes resistance to plain force away (skills.txt's aurastat damageresist), or null for any other skill.
    private StateId? Weakens(SkillId skill)
    {
        if (_weakens.TryGetValue(skill, out var known))
            return known;
        StateId? found = null;
        if (_data.GetTable("skills") is { } table && table.FindColumn("*Id", "Id") is >= 0 and var id && table.FindRow(id, (long)skill) is { } row
            && Enumerable.Range(1, 6).Any(n => table.GetColumnIndex($"aurastat{n}") is >= 0 and var stat && table.GetString(row, stat) == "damageresist")
            && Enum.TryParse<StateId>(table.GetString(row, "auratargetstate"), ignoreCase: true, out var state))
            found = state;
        return _weakens[skill] = found;
    }
}
