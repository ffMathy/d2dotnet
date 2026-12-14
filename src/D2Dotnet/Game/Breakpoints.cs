using System.Collections.Immutable;

namespace D2Dotnet.Game;

/// <summary>An animation a percent on the gear makes faster.</summary>
public enum RateKind
{
    /// <summary>Faster cast rate: the casting of a spell.</summary>
    Cast,

    /// <summary>Faster hit recovery: standing still after a hard hit.</summary>
    HitRecovery,

    /// <summary>Faster block rate: the blocking of a hit.</summary>
    Block,
}

/// <summary>
/// The steps in which faster cast rate, hit recovery and block rate work: an animation takes a whole number of frames, so a
/// percent more is worth nothing until it takes a frame off (a Sorceress casts in 13 frames from 0%, 12 from 9%, 11 from 20%).
/// </summary>
/// <remarks>
/// The formulas (maxroll.gg, "Breakpoints &amp; Animations"): effective = floor(120 × rate / (120 + rate)), at most 75 for a cast;
/// frames = ceil(256 × length / floor(256 × (100 + effective) / 100)) − 1 for a cast, with 50 in place of 100 for a recovery or
/// a block. The lengths are each class's human form with a one-handed weapon; Holy Shield and the shapeshifted Druid have
/// their own, which are not counted.
/// </remarks>
public static class Breakpoints
{
    // Past this much no table has a step left that gear reaches.
    private const int Most = 400;

    /// <summary>The frames the animation takes with <paramref name="percent"/> of its rate.</summary>
    public static int Frames(RateKind rate, CharacterClass characterClass, int percent)
    {
        var effective = percent <= 0 ? 0 : Math.Floor(percent * 120.0 / (percent + 120));
        if (rate == RateKind.Cast)
            effective = Math.Min(effective, 75);
        var start = rate == RateKind.Cast ? 100 : 50;
        return (int)Math.Ceiling(256.0 * Length(rate, characterClass) / Math.Floor(256 * (start + effective) / 100)) - 1;
    }

    /// <summary>The percent that counts of <paramref name="percent"/>: the last step it reaches (0 before the first).</summary>
    public static int Reached(RateKind rate, CharacterClass characterClass, int percent)
    {
        var reached = 0;
        foreach (var step in Steps(rate, characterClass))
        {
            if (step > percent)
                break;
            reached = step;
        }

        return reached;
    }

    /// <summary>The percents from which the animation takes a frame less, rising.</summary>
    public static ImmutableArray<int> Steps(RateKind rate, CharacterClass characterClass) =>
        Tables[(int)rate][Math.Clamp((int)characterClass, 0, Classes - 1)];

    private static readonly int Classes = Enum.GetValues<CharacterClass>().Max(c => (int)c) + 1;

    private static readonly ImmutableArray<ImmutableArray<ImmutableArray<int>>> Tables =
        [.. Enum.GetValues<RateKind>().Select(rate => Enumerable.Range(0, Classes).Select(c => StepsOf(rate, (CharacterClass)c)).ToImmutableArray())];

    private static ImmutableArray<int> StepsOf(RateKind rate, CharacterClass characterClass) =>
        [.. Enumerable.Range(1, Most).Where(p => Frames(rate, characterClass, p) < Frames(rate, characterClass, p - 1))];

    // The animations' lengths in frames (Cast, GetHit, Block).
    private static int Length(RateKind rate, CharacterClass characterClass) => (rate, characterClass) switch
    {
        (RateKind.Cast, CharacterClass.Amazon) => 20,
        (RateKind.Cast, CharacterClass.Assassin) => 17,
        (RateKind.Cast, CharacterClass.Barbarian or CharacterClass.Sorceress) => 14,
        (RateKind.Cast, CharacterClass.Druid) => 15,
        (RateKind.Cast, _) => 16, // Necromancer, Paladin, Warlock
        (RateKind.HitRecovery, CharacterClass.Amazon) => 6,
        (RateKind.HitRecovery, CharacterClass.Assassin or CharacterClass.Barbarian or CharacterClass.Paladin) => 5,
        (RateKind.HitRecovery, CharacterClass.Sorceress) => 8,
        (RateKind.HitRecovery, _) => 7, // Druid, Necromancer, Warlock
        (_, CharacterClass.Amazon or CharacterClass.Assassin or CharacterClass.Paladin) => 3,
        (_, CharacterClass.Barbarian) => 4,
        (_, CharacterClass.Sorceress) => 5,
        _ => 6, // Druid, Necromancer, Warlock
    };
}
