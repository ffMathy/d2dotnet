using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What a charm is, and which is worth carrying: asked by the sale and by the wish list.</summary>
internal static class CharmRules
{
    // The least score (life, resistances, skills...) of a charm worth its cells.
    private const double WorthCarrying = 5;

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public static bool IsCharm(GameDatabase data, Item item) => item.TypeCode is { } type && data.IsItemType(type, "char");

    /// <summary>True for a charm worth carrying for the class.</summary>
    public static bool IsGood(GameDatabase data, GearEvaluator gear, Item item, CharacterClass characterClass) =>
        IsCharm(data, item) && gear.Score(item, characterClass) >= WorthCarrying;
}
