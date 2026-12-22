using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What was answered last, for the questions asked again and again about the same item or the same them. (Read and replaced whole:
// the resistances' worth is worked out on another thread.)
public sealed partial class GearEvaluator
{
    private sealed record Wanted(MainPlayer Character, IReadOnlyList<string> Types);

    private sealed record Weighed(Item Item, MainPlayer Character, IReadOnlyList<Item> Worn, GearNeeds Needs, double? Gain);

    private Wanted? _wanted;
    private Weighed? _gain;

    // Magic not read yet: nothing can be said of what it is worth.
    private static bool IsUnknown(Item item) => !item.IsIdentified && item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted;
}
