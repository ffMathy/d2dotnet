namespace D2Dotnet.Automation.Town;

/// <summary>What she does in each of the town's tasks, as a player would say it, for the panel.</summary>
public static class TownTaskWords
{
    /// <summary>What she does during the task named <paramref name="task"/>; null when nothing of it is seen, or the name is not one of <see cref="TownTaskNames"/>.</summary>
    /// <param name="task">The task's name.</param>
    public static string? Doing(string task) => task switch
    {
        TownTaskNames.PickUpCorpse => "picking up her corpse in town",
        TownTaskNames.RecoverQuestItems => "taking quest items out of the stash",
        TownTaskNames.Identify => "having her finds identified",
        TownTaskNames.TakeStashedUpgrades => "taking better gear out of the stash",
        TownTaskNames.WearOldWeapon => "taking her own weapon in hand again",
        TownTaskNames.Repair => "having her gear repaired",
        TownTaskNames.WearUpgrades => "putting on better gear",
        TownTaskNames.WearSetGroup => "putting on her set's items",
        TownTaskNames.GearMercenary => "giving her mercenary better gear",
        TownTaskNames.CubeUpgrades => "making better runes in the Horadric Cube",
        TownTaskNames.StoreTreasures => "putting rare finds in the stash",
        TownTaskNames.ClearBag => "clearing her bag into the stash",
        TownTaskNames.FreeBeltForHealing => "making room in the belt for healing potions",
        TownTaskNames.HireMercenary => "seeing to her mercenary",
        TownTaskNames.RefillBelt => "filling the belt from her bag",
        TownTaskNames.MergeKeys => "putting her keys together",
        TownTaskNames.Sell => "selling what she has no use for",
        TownTaskNames.CloseDialog => "ending the talk",
        TownTaskNames.HireWithSaleGold => "having her mercenary brought back to life",
        TownTaskNames.BuyMissingGear => "buying gear for what she wears nothing on",
        TownTaskNames.InspectShops => "looking over the shops",
        TownTaskNames.Ammunition => "buying ammunition for her bow",
        TownTaskNames.WearOnSwap => "putting a wand in her second set of hands",
        TownTaskNames.HuntBases => "looking for a runeword's base in the shops of every town",
        TownTaskNames.MakeRunewords => "making a runeword",
        TownTaskNames.CraftItems => "crafting better gear in the Horadric Cube",
        TownTaskNames.BuyPotions => "buying potions and scrolls",
        TownTaskNames.BuyKeys => "buying keys",
        TownTaskNames.Gamble => "gambling for rings, amulets and circlets",
        TownTaskNames.IdentifyLeftovers => "identifying and selling the last of her finds",
        TownTaskNames.CubeRejuvenations => "making rejuvenation potions in the Horadric Cube",
        TownTaskNames.PackInventory => "packing her bag",
        TownTaskNames.KeepReserve => "keeping room in her bag for loot",
        TownTaskNames.StashGold => "putting her gold in the stash",
        TownTaskNames.RepairBroken => "having what is broken repaired",
        TownTaskNames.ReplaceBroken => "replacing what is broken",
        TownTaskNames.TopUpPotions => "buying the potions she is short of",
        _ => null,
    };
}
