namespace D2Dotnet.Game;

/// <summary>What an <see cref="Inventory"/> holds that a player counts on: keys, town portals, the gear's wear.</summary>
/// <remarks>Moved from the SampleBot's <c>Bot.KeysCarried</c>, <c>Bot.TownPortals</c> and <c>Bot.LowestDurability</c> (stage 11).</remarks>
public static class InventoryExtensions
{
    /// <summary>The keys carried in the inventory (the stacks' quantities).</summary>
    public static int KeyCount(this Inventory inventory) =>
        inventory.Items.Where(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.Key)
            .Sum(i => i.GetStat(StatId.Quantity) ?? 1);

    /// <summary>The town portal scrolls carried in the inventory: the Tome of Town Portal's charges and loose scrolls.</summary>
    public static int TownPortalCharges(this Inventory inventory) =>
        inventory.Items.Where(i => i.Location == ItemLocation.Inventory)
            .Sum(i => i.Class == ItemId.TomeOfTownPortal ? i.GetStat(StatId.Quantity) ?? 0 : i.Class == ItemId.ScrollOfTownPortal ? 1 : 0);

    /// <summary>
    /// Whether a smith is worth seeing for an item's wear: not an ethereal one, which none repairs, nor one worn on the weapon swap
    /// for the charges of a skill, which are filled with the repair at more than another such item costs.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>Whether its wear counts.</returns>
    public static bool IsRepairable(this Item item) =>
        !item.IsEthereal && !(item.Location == ItemLocation.Equipped && item.Position.X is 11 or 12
            && item.Stats.Concat(item.BaseStats).Any(s => s.Id == StatId.ItemChargedSkill));

    /// <summary>
    /// The worn items' lowest durability, as a share of their maximum: 0 when one is broken, 1 when nothing wears out.
    /// An ethereal item is left out: no smith repairs one, so its wear is no reason to see them (a broken ethereal pair of
    /// boots sent them to the smith at every visit, and kept every later repair from being seen to have worked).
    /// So is a wand kept on the weapon swap for its charges (<see cref="IsRepairable"/>).
    /// </summary>
    public static double LowestDurability(this Inventory inventory) =>
        inventory.Items.Any(i => i.Location == ItemLocation.Equipped && i.IsBroken && i.IsRepairable()) ? 0 :
        inventory.Items.Where(i => i.Location == ItemLocation.Equipped && i.IsRepairable() && i.GetStat(StatId.Durability) is not null)
            // (An item whose durability does not read is not counted as broken: heavy gloves read "/8", and the smith
            // then has nothing to repair.)
            .Select(i => (Now: i.GetStat(StatId.Durability) ?? 0, Max: i.GetStat(StatId.MaxDurability) ?? 0))
            .Where(d => d.Max > 0).Select(d => (double)d.Now / d.Max).DefaultIfEmpty(1).Min();
}
