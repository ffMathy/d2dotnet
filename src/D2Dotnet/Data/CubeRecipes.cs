using System.Collections.Immutable;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>A Horadric Cube recipe with fixed inputs (cubemain.txt): each of <see cref="Inputs"/> into <see cref="Output"/>.</summary>
/// <param name="Inputs">The items that go into the cube, one entry per item.</param>
/// <param name="Output">What comes out.</param>
public sealed record CubeRecipe(IReadOnlyList<ItemId> Inputs, ItemId Output);

/// <summary>
/// A Horadric Cube upgrade (cubemain.txt): three of <see cref="Main"/> (and the gem, if any) into <see cref="Output"/>,
/// the next rune or the next grade of a gem.
/// </summary>
/// <param name="Main">The rune or gem three of which go in.</param>
/// <param name="Gem">The gem a rune from Thul up wants with it; null for the runes below and for gems.</param>
/// <param name="Output">The next rune, or the gem's next grade.</param>
public sealed record CubeUpgrade(ItemId Main, ItemId? Gem, ItemId Output)
{
    /// <summary>The items that go into the cube: three of <see cref="Main"/>, then the gem.</summary>
    public IReadOnlyList<ItemId> Inputs => Gem is { } gem ? [Main, Main, Main, gem] : [Main, Main, Main];
}

/// <summary>
/// The Horadric Cube recipes a player uses (cubemain.txt): the rune and gem upgrades (moved verbatim from the
/// SampleBot's <c>RuneUpgrades</c>), the Horadric Staff, Khalim's Will and the rejuvenation potions.
/// </summary>
public static class CubeRecipes
{
    // Gem colours by their chipped grade (chipped, flawed, standard, flawless, perfect follow it).
    private static readonly ImmutableArray<ItemId> Colours =
        [ItemId.ChippedAmethyst, ItemId.ChippedTopaz, ItemId.ChippedSapphire, ItemId.ChippedEmerald, ItemId.ChippedRuby, ItemId.ChippedDiamond, ItemId.ChippedSkull];

    // The gem each rune from Thul to Lem wants with it (cubemain.txt).
    private static readonly ImmutableArray<(ItemId Rune, ItemId Gem)> RuneGems =
    [
        (ItemId.ThulRune, ItemId.ChippedTopaz), (ItemId.AmnRune, ItemId.ChippedAmethyst), (ItemId.SolRune, ItemId.ChippedSapphire),
        (ItemId.ShaelRune, ItemId.ChippedRuby), (ItemId.DolRune, ItemId.ChippedEmerald), (ItemId.HelRune, ItemId.ChippedDiamond),
        (ItemId.IoRune, ItemId.FlawedTopaz), (ItemId.LumRune, ItemId.FlawedAmethyst), (ItemId.KoRune, ItemId.FlawedSapphire),
        (ItemId.FalRune, ItemId.FlawedRuby), (ItemId.LemRune, ItemId.FlawedEmerald),
    ];

    /// <summary>
    /// The upgrades of runes (El to Lem: 3 of a rune into the next one, from Thul with a gem as well, a chipped one up
    /// to Hel, then flawed) and gems (3 of a grade into the next, chipped to perfect), runes (the lowest first: what
    /// each makes may round out the next) before gems.
    /// </summary>
    public static readonly IReadOnlyList<CubeUpgrade> Upgrades =
    [
        .. Enumerable.Range(0, ItemId.OrtRune - ItemId.ElRune + 1).Select(n => new CubeUpgrade(ItemId.ElRune + n, null, ItemId.ElRune + n + 1)),
        .. RuneGems.Select(r => new CubeUpgrade(r.Rune, r.Gem, r.Rune + 1)),
        .. Colours.SelectMany(c => Enumerable.Range(0, 4).Select(g => new CubeUpgrade(c + g, null, c + g + 1))),
    ];

    /// <summary>
    /// The upgrades that make what a runeword's runes lack out of the others owned, in the order they are made: empty when none is
    /// lacking, null when the cube cannot make them all. The runeword's own runes are never used up, nor those kept.
    /// </summary>
    /// <param name="runes">The runeword's runes, one entry per rune.</param>
    /// <param name="owned">The runes and gems owned, by kind.</param>
    /// <param name="kept">How many of a rune are kept for something else; null: none.</param>
    public static IReadOnlyList<CubeUpgrade>? StepsTo(IEnumerable<ItemId> runes, IReadOnlyDictionary<ItemId, int> owned, Func<ItemId, int>? kept = null)
    {
        ArgumentNullException.ThrowIfNull(runes);
        ArgumentNullException.ThrowIfNull(owned);
        var takes = runes.GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
        var lacks = takes.ToDictionary(t => t.Key, t => Math.Max(0, t.Value - owned.GetValueOrDefault(t.Key)));
        var gems = new Dictionary<ItemId, int>();
        var steps = new List<CubeUpgrade>();
        // The highest rune first: what it is made of may be lacking in turn.
        for (var rune = ItemId.ZodRune; rune >= ItemId.ElRune; rune--)
        {
            if (lacks.GetValueOrDefault(rune) is not (> 0 and var count))
                continue;
            if (Upgrades.FirstOrDefault(u => u.Output == rune) is not { } upgrade)
                return null;
            if (upgrade.Gem is { } gem && (gems[gem] = gems.GetValueOrDefault(gem) + count) > owned.GetValueOrDefault(gem))
                return null;
            steps.AddRange(Enumerable.Repeat(upgrade, count));
            var spare = Math.Max(0, owned.GetValueOrDefault(upgrade.Main) - Math.Max(takes.GetValueOrDefault(upgrade.Main), kept?.Invoke(upgrade.Main) ?? 0));
            lacks[upgrade.Main] = lacks.GetValueOrDefault(upgrade.Main) + Math.Max(0, 3 * count - spare);
        }

        steps.Reverse();
        return steps;
    }

    /// <summary>A gem of any grade, skulls included.</summary>
    public static bool IsGem(ItemId item) => Colours.Any(c => item >= c && item <= c + 4);

    /// <summary>The Horadric Staff: the Staff of Kings and the Amulet of the Viper.</summary>
    public static readonly CubeRecipe HoradricStaff = new([ItemId.StaffOfKings, ItemId.AmuletOfTheViper], ItemId.HoradricStaff);

    /// <summary>Khalim's Will: Khalim's Flail, Eye, Brain and Heart.</summary>
    public static readonly CubeRecipe KhalimsWill =
        new([ItemId.KhalimsFlail, ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart], ItemId.KhalimsWill);

    /// <summary>The healing potions (any) a rejuvenation takes.</summary>
    public const int RejuvenationHealingPotions = 3;

    /// <summary>The mana potions (any) a rejuvenation takes.</summary>
    public const int RejuvenationManaPotions = 3;

    /// <summary>
    /// What three healing potions and three mana potions make with <paramref name="gem"/>: a rejuvenation potion with a
    /// chipped gem, a full one with a standard gem; null with any other item.
    /// </summary>
    public static ItemId? RejuvenationFrom(Item gem) =>
        gem.IsChippedGem ? ItemId.RejuvenationPotion : gem.IsStandardGem ? ItemId.FullRejuvenationPotion : null;

    /// <summary>
    /// The rejuvenation recipe with these inputs: the healing and mana potions (<see cref="RejuvenationHealingPotions"/>
    /// and <see cref="RejuvenationManaPotions"/> of them) and a chipped or standard gem.
    /// </summary>
    /// <exception cref="ArgumentException">Not three of each potion, or the gem is neither chipped nor standard.</exception>
    public static CubeRecipe Rejuvenation(IReadOnlyList<Item> healing, IReadOnlyList<Item> mana, Item gem)
    {
        if (healing.Count != RejuvenationHealingPotions || mana.Count != RejuvenationManaPotions)
            throw new ArgumentException($"A rejuvenation takes {RejuvenationHealingPotions} healing and {RejuvenationManaPotions} mana potions.");
        var output = RejuvenationFrom(gem) ?? throw new ArgumentException($"A {gem.Class} makes no rejuvenation.", nameof(gem));
        return new CubeRecipe([.. healing.Concat(mana).Select(i => i.Class), gem.Class], output);
    }
}
