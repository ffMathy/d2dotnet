using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What an item asks of who wears it.
public sealed partial class GearEvaluator
{
    // An ethereal item asks ten less of each.
    private const int EtherealAsksLess = 10;

    /// <summary>The strength the item asks: its base's, less for an ethereal one and by what its magic takes off ("Requirements -20%").</summary>
    public static int RequiredStrength(Item item) => Required(item, (item ?? throw new ArgumentNullException(nameof(item))).Info?.RequiredStrength ?? 0);

    /// <summary>The dexterity the item asks (see <see cref="RequiredStrength"/>).</summary>
    public static int RequiredDexterity(Item item) => Required(item, (item ?? throw new ArgumentNullException(nameof(item))).Info?.RequiredDexterity ?? 0);

    private static int Required(Item item, int ofBase) =>
        ofBase == 0 ? 0 : Math.Max(0, ofBase + ofBase * (item.GetStat(StatId.Requirements) ?? 0) / 100 - (item.IsEthereal ? EtherealAsksLess : 0));
}
