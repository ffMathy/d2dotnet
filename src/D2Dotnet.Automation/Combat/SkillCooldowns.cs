using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// When each skill the game makes her wait for (<see cref="SkillTableAttack.CooldownOf"/>) was cast last, whoever of her
/// tactics cast it: a cast before the wait is over does nothing.
/// </summary>
public sealed class SkillCooldowns
{
    private readonly TimeProvider _time;
    private readonly Dictionary<SkillId, DateTimeOffset> _castAt = [];

    /// <summary>The casts timed by <paramref name="time"/>.</summary>
    public SkillCooldowns(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>The skill was cast now.</summary>
    public void Cast(SkillId skill) => _castAt[skill] = _time.GetUtcNow();

    /// <summary>True while the game would not cast the skill again.</summary>
    public bool Cooling(SkillId skill) =>
        _castAt.TryGetValue(skill, out var at) && _time.GetUtcNow() < at + SkillTableAttack.CooldownOf(skill);
}
