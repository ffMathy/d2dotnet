using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

/// <summary>
/// What a class can hold in its hands beyond the usual (a one-handed weapon and a shield, or a two-handed weapon). The game has
/// these rules in its code, not in its tables: the Barbarian fights with two one-handed weapons and holds a two-handed sword in
/// one hand, the Assassin wears a claw on each hand, the Warlock's Levitate leaves a hand free for a grimoire beside a
/// two-handed weapon. The types are itemtypes.txt's codes.
/// </summary>
public sealed record HandRules
{
    /// <summary>A weapon and a shield, or a two-handed weapon.</summary>
    public static HandRules Usual { get; } = new();

    /// <summary>The types of one-handed weapon of which one can be held in each hand; empty for a class that fights with one.</summary>
    public IReadOnlyList<string> SecondWeapons { get; init; } = [];

    /// <summary>The types of two-handed weapon the class holds in one hand.</summary>
    public IReadOnlyList<string> TwoHandersInOneHand { get; init; } = [];

    /// <summary>The skill that lets it hold them so; null when it always can.</summary>
    public SkillId? TwoHandersBy { get; init; }

    /// <summary>The types that go in the other hand beside a two-handed weapon; empty for any shield.</summary>
    public IReadOnlyList<string> BesideTwoHanders { get; init; } = [];

    /// <summary>Whether the weapon takes both their hands: a two-handed one, but for a class that holds its kind in one.</summary>
    public bool TakesBoth(GameDatabase data, MainPlayer player, Item weapon)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(weapon);
        return weapon.Info?.IsTwoHanded == true
               && !((TwoHandersBy is not { } skill || (player.Skills.TryGetValue(skill, out var points) && points.Learned > 0))
                    && weapon.TypeCode is { } type && TwoHandersInOneHand.Any(t => data.IsItemType(type, t)));
    }
}
