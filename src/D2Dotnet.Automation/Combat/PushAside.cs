using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>The build's skill that throws a monster back (<see cref="CharacterProfile.PushAside"/>), cast at one that stands in the way: of the only way on, when nothing of the character's hurts it, or of a run out of a danger.</summary>
// (Kessra stood 53 s between two Jungle Hunters immune to lightning in a passage of the Spider Forest, "cleared from here" 40 times with nobody hurt, and drank four healing potions;
// run4443 16:47:25-16:48:18, 29 December 2026. Psychic Hammer throws back every normal monster and one or two in three of the others, away from the character: skills.txt's Param3 and 4,
// strategywiki.org "Shadow Disciplines".)
public sealed class PushAside
{
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly StepScope _steps;
    private readonly ILogger _logger;

    /// <summary>Pushes through <paramref name="cast"/>.</summary>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which skill.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public PushAside(SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, StepScope steps, ILogger<PushAside>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(steps);
        (_mana, _cast, _profiles, _steps) = (mana, cast, profiles, steps);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Whether nothing throws a monster back, whatever is cast at it (null: every one is).</summary>
    public Func<Monster, bool>? StandsFirm { get; init; }

    /// <summary>Throws <paramref name="who"/> back; false when nothing does, when the character has no such skill, or not the mana for it.</summary>
    /// <param name="player">The character, as just read.</param>
    /// <param name="who">Who stands in the way.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public async Task<bool> TryAsync(MainPlayer player, Monster who, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(who);
        if (StandsFirm?.Invoke(who) == true || _profiles.For(player).PushAside is not { } push || !player.Skills.ContainsKey(push) || !_mana.CanCast(player, push) || !_cast.CanSelect(player, push))
            return false;
        var name = SkillWords.Of(push);
        await _steps.MarkAsync($"throwing the {who.Class} out of the way with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, who, push, "PushAside", cancellationToken).ConfigureAwait(false))
            return false;
        CombatLog.Line(_logger, $"{who.Class} in the way: thrown back with {name}.");
        return true;
    }
}
