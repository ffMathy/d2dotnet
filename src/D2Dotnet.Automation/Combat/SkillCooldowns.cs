using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// When each skill the game makes them wait for (<see cref="CooldownOf"/>) was cast last, whoever of their
/// tactics cast it: a cast before the wait is over does nothing.
/// </summary>
public sealed class SkillCooldowns
{
    private readonly TimeProvider _time;
    private readonly Dictionary<SkillId, DateTimeOffset> _castAt = [];

    private readonly Func<SkillTraits>? _traits; // (read at the first cast: the game's files need not be there before)

    /// <summary>The casts timed by <paramref name="time"/>.</summary>
    /// <param name="time">The clock.</param>
    /// <param name="traits">How long each skill is at the spot it was cast at (the Meteor's fall alone when null).</param>
    public SkillCooldowns(TimeProvider time, Func<SkillTraits>? traits = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        (_time, _traits) = (time, traits);
    }

    private readonly List<(SkillId Skill, Point At, DateTimeOffset Lands)> _falling = [];

    /// <summary>The skill was cast now, at <paramref name="at"/> when it is one that comes down on a spot (<see cref="FallOf"/>).</summary>
    public void Cast(SkillId skill, Point? at = null)
    {
        var now = _time.GetUtcNow();
        _castAt[skill] = now;
        _refused.Remove(skill);
        _refusedFrom.Remove(skill);
        _falling.RemoveAll(f => f.Lands <= now);
        if (at is { } spot && CoverOf(skill) is { Ticks: > 0 } cover)
            _falling.Add((skill, spot, now + cover));
    }

    /// <summary>
    /// How long after its cast the skill comes down: a Meteor falls for 60 frames of 25 a second (missiles.txt,
    /// meteorcenter's Range), whatever walked away meanwhile is missed.
    /// </summary>
    public static TimeSpan FallOf(SkillId skill) => skill == SkillId.Meteor ? TimeSpan.FromSeconds(2.4) : TimeSpan.Zero;

    /// <summary>
    /// How long after its cast whoever stands at its spot is seen to by it: until a Meteor is down, while a Blizzard rains
    /// (<see cref="SkillTrait.AtItsSpot"/>).
    /// </summary>
    public TimeSpan CoverOf(SkillId skill) => _traits?.Invoke().Find(skill)?.AtItsSpot is { Ticks: > 0 } cover ? cover : FallOf(skill);

    // How far from its spot one is hit, in subtiles.
    internal const int Blast = 5;

    /// <summary>True while one cast before, whichever skill, is still to come down (or rains) on the spot.</summary>
    public bool SeenTo(Point at) => _falling.Any(f => f.Lands > _time.GetUtcNow() && f.At.DistanceTo(at) <= Blast);

    /// <summary>Those that fall (a Meteor, not what rains already) and land within <paramref name="within"/>: where, and in how long.</summary>
    internal IReadOnlyList<(SkillId Skill, Point At, TimeSpan In)> Landing(TimeSpan within)
    {
        var now = _time.GetUtcNow();
        return [.. _falling.Where(f => FallOf(f.Skill) > TimeSpan.Zero && f.Lands > now && f.Lands - now <= within).Select(f => (f.Skill, f.At, f.Lands - now))];
    }

    /// <summary>True while one cast before is still to come down within <paramref name="within"/> of the spot.</summary>
    public bool FallingOn(SkillId skill, Point at, int within) =>
        _falling.Any(f => f.Skill == skill && f.Lands > _time.GetUtcNow() && f.At.DistanceTo(at) <= within);

    /// <summary>
    /// The blasts still to come down on the spot, each with how much of it is left: all of a Meteor until it lands, of a
    /// Blizzard what has not rained yet.
    /// </summary>
    /// <param name="at">The spot.</param>
    /// <param name="velocity">What stands there walks on so many subtiles a second: where it is when a blast lands counts. Null: it stays.</param>
    public IEnumerable<(SkillId Skill, double Left)> Falling(Point at, (double X, double Y)? velocity = null)
    {
        var now = _time.GetUtcNow();
        // (What rains takes off it from now on; what falls does so as it lands.)
        Point Then(SkillId skill, DateTimeOffset lands) => velocity is not { } v || FallOf(skill) <= TimeSpan.Zero
            ? at
            : new Point((int)Math.Round(at.X + v.X * (lands - now).TotalSeconds), (int)Math.Round(at.Y + v.Y * (lands - now).TotalSeconds));
        return _falling.Where(f => f.Lands > now && f.At.DistanceTo(Then(f.Skill, f.Lands)) <= Blast)
            .Select(f => (f.Skill, FallOf(f.Skill) > TimeSpan.Zero ? 1 : Math.Clamp((f.Lands - now) / CoverOf(f.Skill), 0, 1)));
    }

    /// <summary>
    /// True while the game shows the character waiting for a skill to cool (<see cref="StateId.Cooldown"/>); null: the table's time alone counts.
    /// </summary>
    // (Fissure's 50 frames are 2.0 s, and the game refused every click up to some 2.5 s after the cast, the state still on: eight such rounds
    // of clicks at Baal's waves alone, run3884 00:16:59-00:18:30.)
    public Func<bool>? StateShown { get; init; }

    // How long past the table's time the state is taken for this skill's: another skill's keeps it on as well, and must not hold this one back for good.
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1);

    private readonly Dictionary<SkillId, DateTimeOffset> _refused = [];

    /// <summary>The game took no click for the skill, showing the character waiting for one to cool: another is cast for <paramref name="time"/> before it is tried again.</summary>
    // (Over by the table and by the second after it, and still refused: 40 of a Druid's 74 bursts of Fissure at Blood Raven were 13 clicks and
    // 0.9 s for nothing, the character standing with Firestorm at hand; run4074 08:31:25-08:32:55, 25 December 2026.)
    internal void Refused(SkillId skill, TimeSpan time) => _refused[skill] = _time.GetUtcNow() + time;

    /// <summary>Whether the game refused the skill a moment ago (<see cref="Refused"/>).</summary>
    internal bool WasRefused(SkillId skill) => _refused.TryGetValue(skill, out var until) && until > _time.GetUtcNow();

    private readonly Dictionary<SkillId, (Point From, Point At, DateTimeOffset Until)> _refusedFrom = [];

    // How long a spot is remembered as one the game casts the skill at from nowhere near here, and how far either may have moved for it still to hold.
    private static readonly TimeSpan SpotRefused = TimeSpan.FromSeconds(10);

    private const int SameSpot = 2;

    /// <summary>So many clicks in a row the game took none of, the character standing and nothing cooling: it will take none from here at this spot.</summary>
    // (Of 2,282 casts that went, 26 and 27 December 2026, none had more than two. Blizzard at a Bone Archer in the Jail was clicked on 64 times in 7 s, the character shot
    // at from 88 to 77 % life with all of their mana; run4233 08:09:48-08:09:54. Why the game takes none is not known: no wall nor door lay between.)
    internal const int UntakenClicks = 4;

    /// <summary>The game cast nothing in a whole burst of clicks from <paramref name="from"/> at <paramref name="at"/>: another skill there, until one of the two is elsewhere.</summary>
    // (Abyss at a Ghoul Lord across the void of the Arcane Sanctuary: the arms went up, no mana went, ten times over in 11 s, with Miasma Chains at
    // hand, which flew there; run4160 10:11:06-10:11:17, 26 December 2026. Its start function validates the target's spot, by the D2R Data Guide,
    // locbones.github.io/D2R_DataGuide, which does not say how.)
    internal void RefusedFrom(SkillId skill, Point from, Point at) => _refusedFrom[skill] = (from, at, _time.GetUtcNow() + SpotRefused);

    /// <summary>Whether the game refused the skill a moment ago from here at this spot (<see cref="RefusedFrom"/>).</summary>
    internal bool WasRefusedFrom(SkillId skill, Point from, Point at) => _refusedFrom.TryGetValue(skill, out var no) && no.Until > _time.GetUtcNow()
        && no.From.DistanceTo(from) <= SameSpot && no.At.DistanceTo(at) <= SameSpot;

    /// <summary>True while the game would not cast the skill again.</summary>
    public bool Cooling(SkillId skill) => CoolsFor(skill) > TimeSpan.Zero;

    /// <summary>How long until the game would cast the skill again; zero when it would now.</summary>
    public TimeSpan CoolsFor(SkillId skill)
    {
        if (!_castAt.TryGetValue(skill, out var at) || CooldownOf(skill) is not { Ticks: > 0 } cooldown)
            return TimeSpan.Zero;
        var left = at + cooldown - _time.GetUtcNow();
        if (left > TimeSpan.Zero)
            return left;
        // (Over by the table, and the state still on: a frame more, and looked at again.)
        return left > -Late && !AnotherCools(skill) && StateShown?.Invoke() == true ? GameFrames.One : TimeSpan.Zero;
    }

    // Whether the state shown is another skill's: one still cooling by the table, or one whose click the game just refused.
    // (One state for them all: with Fissure cooling, a Firestorm cast 0.7 s before counted as cooling too, nothing was ready, and Fissure was
    // clicked on 13 times; six such bursts in run4076 08:54-09:02, 25 December 2026.)
    private bool AnotherCools(SkillId skill) =>
        _castAt.Any(c => c.Key != skill && (WasRefused(c.Key) || c.Value + CooldownOf(c.Key) > _time.GetUtcNow()));

    /// <summary>The game's wait after a cast of <paramref name="skill"/> before it can be cast again (<see cref="SkillTrait.Cooldown"/>); none without the tables.</summary>
    public TimeSpan CooldownOf(SkillId skill) => _traits?.Invoke().Find(skill)?.Cooldown ?? TimeSpan.Zero;

    /// <summary>What the game's tables say of the skill; null without them.</summary>
    internal SkillTrait? TraitOf(SkillId skill) => _traits?.Invoke().Find(skill);
}
