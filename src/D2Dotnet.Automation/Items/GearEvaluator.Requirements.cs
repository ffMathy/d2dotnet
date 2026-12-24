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

    /// <summary>The stat points a level gives.</summary>
    internal const int PointsALevel = 5;

    /// <summary>
    /// The levels whose points a base may wait for. The guides put points in Strength and Dexterity only for gear at hand, and
    /// choose another base where one asks Dexterity (Gamer Guides' "Stat Points"; Maxroll's Blizzard Sorceress: "enough ... to
    /// equip your gear", the rest Vitality; a Crystal Sword for Spirit: read 2026-12-14): 43 Strength and no Dexterity, where a
    /// Phase Blade asks 136 Dexterity and a Cryptic Sword 109 (weapons.txt).
    /// </summary>
    internal const int LevelsForABase = 2;

    /// <summary>The points the character has to put in, and those the next <paramref name="levels"/> levels give.</summary>
    internal static int PointsToCome(MainPlayer player, int levels) => (player.GetStat(StatId.StatPoints) ?? 0) + levels * PointsALevel;

    /// <summary>What a point in Vitality would be worth to them, as their gear is weighed: what a point for their gear costs.</summary>
    internal double PointWorth(MainPlayer player) => Needs(player).LifePerVitality;

    /// <summary>
    /// As <see cref="CanWear(MainPlayer, Item)"/>, with the strength and dexterity of what the character wears beside it, as the game has
    /// it: the gear and the charms give theirs, what comes off for the item does not, nor does a piece that could itself only be
    /// worn by the help of one that comes off.
    /// </summary>
    internal bool CanWear(MainPlayer player, Item item, IReadOnlyList<Item> beside) => ShortOf(player, item, beside) is { Total: 0 };

    /// <summary>The strength and dexterity the character lacks for the item, with what the character wears beside it; null when points would not help (their class, their level).</summary>
    internal PointsShort? ShortOf(MainPlayer player, Item item, IReadOnlyList<Item> beside)
    {
        if (item.Info is not { } info || !IsForClass(item, player.Class) || player.Level < RequiredLevel(item, info, player.Class))
            return null;
        var (strength, dexterity) = (player.BaseStats.GetValue(StatId.Strength) ?? 0, player.BaseStats.GetValue(StatId.Dexterity) ?? 0);
        var (asksStrength, asksDexterity) = (RequiredStrength(item), RequiredDexterity(item));
        if (strength >= asksStrength && dexterity >= asksDexterity)
            return default(PointsShort);
        (strength, dexterity) = With((strength, dexterity), [.. beside.Where(b => b.Id != item.Id && !MakesWay(player, b, item))]).Has;
        return new PointsShort(Math.Max(0, asksStrength - strength), Math.Max(0, asksDexterity - dexterity));
    }

    // What comes off for the item. (Either ring may: neither is counted on for a ring, which asks nothing anyway.)
    private bool MakesWay(MainPlayer player, Item worn, Item item)
    {
        var (slot, its) = (SlotOf(item), SlotOf(worn));
        return its != GearSlot.None && (its == slot || (slot == GearSlot.Weapon && its == GearSlot.Shield && TakesBoth(player, item))
            || (slot == GearSlot.Shield && its == GearSlot.Weapon && TakesBoth(player, worn)));
    }

    // Their strength and dexterity with the gear on, put on piece by piece: one that would be held only by its own or by a piece
    // that in turn is held by it gives nothing (Basin Wiki, "Requirements").
    private static ((int Strength, int Dexterity) Has, int On) With((int Strength, int Dexterity) own, List<Item> gear)
    {
        var on = 0;
        for (var any = true; any;)
        {
            any = false;
            for (var i = gear.Count - 1; i >= 0; i--)
            {
                if (RequiredStrength(gear[i]) > own.Strength || RequiredDexterity(gear[i]) > own.Dexterity)
                    continue;
                own = (own.Strength + (gear[i].GetStat(StatId.Strength) ?? 0), own.Dexterity + (gear[i].GetStat(StatId.Dexterity) ?? 0));
                gear.RemoveAt(i);
                (on, any) = (on + 1, true);
            }
        }

        return (own, on);
    }

    // Whether the rest of what the character wears stays on with the item in place of what makes way for it (the belt whose Strength holds the armour).
    private bool HoldsTheRest(MainPlayer player, Item item, IReadOnlyList<Item> equipped)
    {
        // (Only what is replaced takes its Strength and Dexterity with it.)
        var replaced = equipped.Where(e => MakesWay(player, e, item) && (SlotOf(item) != GearSlot.Ring || e.Id == Replaces(item, player, equipped)?.Id)).ToList();
        if (replaced.TrueForAll(r => (r.GetStat(StatId.Strength) ?? 0) <= 0 && (r.GetStat(StatId.Dexterity) ?? 0) <= 0))
            return true;
        var own = (player.BaseStats.GetValue(StatId.Strength) ?? 0, player.BaseStats.GetValue(StatId.Dexterity) ?? 0);
        var rest = equipped.Where(e => replaced.TrueForAll(r => r.Id != e.Id)).ToList();
        return With(own, [.. rest, item]).On > With(own, [.. equipped]).On - replaced.Count;
    }

    /// <summary>
    /// True when the item (identified) can be worn and the worn set is clearly better with it (<see cref="Gain"/> above
    /// <paramref name="margin"/>; an empty slot gains from anything wearable).
    /// </summary>
    public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(equipped);
        equipped = InHand(equipped);
        // Kept out by a few points of Strength alone and clearly better: Strength is raised for it from then on ("enough
        // Strength for the gear"). (Stage 39: GearStrengthGoal's.)
        Strength.Consider(this, item, player, equipped);
        return SlotOf(item) != GearSlot.None && CanWear(player, item, equipped) && Better(item, player, equipped, margin) && HoldsTheRest(player, item, equipped);
    }

    /// <summary>As <see cref="IsUpgrade"/>, whether the character can wear it or not yet.</summary>
    internal bool Better(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin)
    {
        var slot = SlotOf(item);
        if (Gain(item, player, equipped) is not { } gain || (slot == GearSlot.Shield && equipped.Any(e => SlotOf(e) == GearSlot.Weapon && TakesBoth(player, e))))
            return false;
        var worn = equipped.Where(e => SlotOf(e) == slot).ToList();
        // Anything wearable beats an empty slot (a belt adds potion rows even with no magic on it).
        return worn.Count == 0 || (slot == GearSlot.Ring && worn.Count < 2) || gain > margin;
    }
}

/// <summary>The points of Strength and Dexterity something asks beyond what the character has.</summary>
internal readonly record struct PointsShort(int Strength, int Dexterity)
{
    public int Total => Strength + Dexterity;

    /// <summary>"2 strength and 12 dexterity".</summary>
    public override string ToString() => string.Join(" and ", new[] { (Strength, "strength"), (Dexterity, "dexterity") }.Where(s => s.Item1 > 0).Select(s => $"{s.Item1} {s.Item2}"));
}
