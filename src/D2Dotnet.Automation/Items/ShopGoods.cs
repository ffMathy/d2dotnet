using D2Dotnet.Data;

namespace D2Dotnet.Automation.Items;

/// <summary>What the game's rules say of a shop's weapons and armour before it is opened: their item level, and whether any of them is plain.</summary>
internal static class ShopGoods
{
    /// <summary>The item level from which every weapon and piece of armour in a shop is magic.</summary>
    // (diablo2.diablowiki.net, Socket: "all ilvl>=25 items will spawn with magic quality"; and of the goods counted in shop-sockets.txt, none of some 58,000
    // in Nightmare's and Hell's shops was plain, nor of 13,900 in those of Normal's Acts 4 and 5.)
    internal const int AllMagicFrom = 25;

    /// <summary>
    /// The item level of a shop's goods: the character's level and five more, in Normal at most 12, 20, 28, 36 and 45 by act.
    /// </summary>
    // (https://classic.battle.net/diablo2exp/basics/vendors.shtml and the item generation guides agree; the game's memory does not
    // show an item's level.)
    internal static int ItemLevel(Difficulty difficulty, ActId act, int level) =>
        difficulty == Difficulty.Normal ? Math.Min(level + 5, act switch { ActId.Act1 => 12, ActId.Act2 => 20, ActId.Act3 => 28, ActId.Act4 => 36, _ => 45 }) : level + 5;

    /// <summary>Whether <paramref name="act"/>'s shops sell plain weapons and armour in <paramref name="difficulty"/> to a character of <paramref name="level"/>.</summary>
    internal static bool AnyPlain(Difficulty difficulty, ActId act, int level) => ItemLevel(difficulty, act, level) < AllMagicFrom;

    /// <summary>Whether <paramref name="vendor"/> sells plain weapons and armour in <paramref name="difficulty"/> to a character of <paramref name="level"/>.</summary>
    internal static bool AnyPlain(Difficulty difficulty, MonsterId vendor, int level) =>
        ActOf(vendor) is not { } act || AnyPlain(difficulty, act, level);

    /// <summary>Whether <paramref name="act"/>'s shops can have a plain <paramref name="kind"/> with <paramref name="sockets"/> sockets for a character of <paramref name="level"/>.</summary>
    internal static bool CanHave(GameDatabase data, Difficulty difficulty, ActId act, int level, ItemInfo kind, int sockets) =>
        AnyPlain(difficulty, act, level) && data.SocketRules.Cap(kind, ItemLevel(difficulty, act, level)) >= sockets;

    /// <summary>The act whose town <paramref name="vendor"/> sells weapons and armour in; null when in none.</summary>
    internal static ActId? ActOf(MonsterId vendor) => TownNpcs.All.FirstOrDefault(t => t.GearShops.Contains(vendor))?.Act;
}
