namespace D2Dotnet.Automation.Town;

/// <summary>What the character does in each of the town's tasks, as a player would say it, for the panel.</summary>
public static class TownTaskWords
{
    /// <summary>What the character does during the task named <paramref name="task"/>; null when nothing of it is seen, or the name is not one of <see cref="TownTaskNames"/>.</summary>
    /// <param name="task">The task's name.</param>
    public static string? Doing(string task) => task switch
    {
        TownTaskNames.PickUpCorpse => "picking up their corpse in town",
        TownTaskNames.RecoverQuestItems => "taking quest items out of the stash",
        TownTaskNames.Identify => "having their finds identified",
        TownTaskNames.TakeStashedUpgrades => "taking better gear out of the stash",
        TownTaskNames.WearOldWeapon => "taking their own weapon in hand again",
        TownTaskNames.Repair => "having their gear repaired",
        TownTaskNames.WearUpgrades => "putting on better gear",
        TownTaskNames.WearSetGroup => "putting on their set's items",
        TownTaskNames.GearMercenary => "giving their mercenary better gear",
        TownTaskNames.CubeUpgrades => "making better runes in the Horadric Cube",
        TownTaskNames.StoreTreasures => "putting rare finds in the stash",
        TownTaskNames.ClearBag => "clearing their bag into the stash",
        TownTaskNames.FreeBeltForHealing => "making room in the belt for healing potions",
        TownTaskNames.HireMercenary => "seeing to their mercenary",
        TownTaskNames.RefillBelt => "filling the belt from their bag",
        TownTaskNames.MergeKeys => "putting their keys together",
        TownTaskNames.Sell => "selling what the character has no use for",
        TownTaskNames.IdentifyWhenShort => "finding out what their finds are worth",
        TownTaskNames.SellWhenShort => "selling loot to pay for potions and their mercenary",
        TownTaskNames.CloseDialog => "ending the talk",
        TownTaskNames.HireWithSaleGold => "having their mercenary brought back to life",
        TownTaskNames.BuyMissingGear => "buying gear for what the character wears nothing on",
        TownTaskNames.BuyBetterWeapon => "looking for a better weapon",
        TownTaskNames.InspectShops => "looking over the shops",
        TownTaskNames.Ammunition => "buying ammunition for their bow",
        TownTaskNames.WearOnSwap => "putting a wand in their second set of hands",
        TownTaskNames.HuntBases => "looking for a runeword's base in the shops of every town",
        TownTaskNames.MakeRunewords => "making a runeword",
        TownTaskNames.CraftItems => "crafting better gear in the Horadric Cube",
        TownTaskNames.BuyPotions => "buying potions and scrolls",
        TownTaskNames.BuyKeys => "buying keys",
        TownTaskNames.Gamble => "gambling for rings, amulets and circlets",
        TownTaskNames.IdentifyLeftovers => "identifying and selling the last of their finds",
        TownTaskNames.CubeRejuvenations => "making rejuvenation potions in the Horadric Cube",
        TownTaskNames.PackInventory => "packing their bag",
        TownTaskNames.KeepReserve => "keeping room in their bag for loot",
        TownTaskNames.StashGold => "putting their gold in the stash",
        TownTaskNames.RepairBroken => "having what is broken repaired",
        TownTaskNames.ReplaceBroken => "replacing what is broken",
        TownTaskNames.TopUpPotions => "buying the potions the character is short of",
        _ => null,
    };
}
