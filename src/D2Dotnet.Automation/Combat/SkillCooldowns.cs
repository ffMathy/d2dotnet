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

    private readonly List<(SkillId Skill, Point At, DateTimeOffset Lands)> _falling = [];

    /// <summary>The skill was cast now, at <paramref name="at"/> when it is one that comes down on a spot (<see cref="FallOf"/>).</summary>
    public void Cast(SkillId skill, Point? at = null)
    {
        var now = _time.GetUtcNow();
        _castAt[skill] = now;
        _falling.RemoveAll(f => f.Lands <= now);
        if (at is { } spot && FallOf(skill) is { Ticks: > 0 } fall)
            _falling.Add((skill, spot, now + fall));
    }

    /// <summary>
    /// How long after its cast the skill comes down: a Meteor falls for 60 frames of 25 a second (missiles.txt,
    /// meteorcenter's Range), whatever walked away meanwhile is missed.
    /// </summary>
    public static TimeSpan FallOf(SkillId skill) => skill == SkillId.Meteor ? TimeSpan.FromSeconds(2.4) : TimeSpan.Zero;

    /// <summary>True while one cast before is still to come down within <paramref name="within"/> of the spot.</summary>
    public bool FallingOn(SkillId skill, Point at, int within) =>
        _falling.Any(f => f.Skill == skill && f.Lands > _time.GetUtcNow() && f.At.DistanceTo(at) <= within);

    /// <summary>True while the game would not cast the skill again.</summary>
    public bool Cooling(SkillId skill) =>
        _castAt.TryGetValue(skill, out var at) && _time.GetUtcNow() < at + SkillTableAttack.CooldownOf(skill);
}
