using D2Dotnet.Automation.Characters;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 47 of the architecture's migration: the Lower Resist wand rule (section 5.9's "Lower Resist wand" for the Amazon). The
// research (Maxroll's leveling guides): a Wand of Lower Resistance bought from Akara or Drognan in Nightmare at levels 30
// to 35, kept on the weapon swap, its charges cast at a monster the build's element does not hurt. Here as a rule over the
// profile: a curse of its immunity fallback the character has no points in is wanted on the swap, from Nightmare and level 30; a
// weapon with charges of it is bought when the shops are looked over, and put on the swap's weapon hand.

/// <summary>Curses wanted from a weapon on the swap (a Wand of Lower Resistance), and the weapon for them.</summary>
public static class SwapCurses
{
    /// <summary>The level from which a curse is wanted on the swap (the guides buy the wand at 30 to 35).</summary>
    public const int FromLevel = 30;

    /// <summary>The difficulty from which a curse is wanted on the swap (Nightmare's resistances).</summary>
    public const Difficulty FromDifficulty = Difficulty.Nightmare;

    /// <summary>The fewest charges a weapon bought for the swap has (a wand nearly spent is no use).</summary>
    public const int MinCharges = 5;

    /// <summary>
    /// The curses of <paramref name="profile"/>'s immunity fallback that <paramref name="player"/> has no points in, wanted
    /// from a weapon on the swap from <see cref="FromLevel"/> in <see cref="FromDifficulty"/> on; empty before, and for a
    /// build that casts its curses itself (the Bone Necromancer's Amplify Damage).
    /// </summary>
    public static IReadOnlyList<SkillId> Wanted(CharacterProfile profile, MainPlayer player, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        if (difficulty < FromDifficulty || player.Level < FromLevel)
            return [];
        return (profile.Immunity.Curses ?? []).Where(c => !Own(player, c)).ToList();
    }

    // What leaps over who stands in the way, of the character's own.
    private static bool LeapsItself(MainPlayer player) =>
        new[] { SkillId.Teleport, SkillId.Leap, SkillId.LeapAttack, SkillId.BladeWarp }.Any(s => Own(player, s));

    /// <summary>
    /// What is wanted from a weapon on the swap: the curses (<see cref="Wanted"/>), else, for one on foot whose attack only goes round them, Teleport, to get past those it does not reach.
    /// </summary>
    // (Maxroll's Zeal Paladin names a Staff of Teleportation for who has no Enigma. In the tunnels of the Maggot Lair a Paladin's hammers do not come to whoever stands east of them, and those do
    // not follow: 55 steps back for nothing in runs 4642 to 4646, most with no hammer and no kill in the half minute after, 2 January 2027.)
    internal static IReadOnlyList<SkillId> WantedCharges(CharacterProfile profile, MainPlayer player, Difficulty difficulty) =>
        Wanted(profile, player, difficulty) is { Count: > 0 } curses ? curses
            : difficulty >= FromDifficulty && player.Level >= FromLevel && profile.Style.Kind == CombatKind.Stationary && !LeapsItself(player) ? [SkillId.Teleport] : [];

    // Teleport comes on staves, held in both hands; a curse on wands.
    private static bool FitsTheSwap(Item item, SkillId skill) => skill == SkillId.Teleport || item.Info?.IsTwoHanded != true;

    // Their own points in the skill: a level read with no charges (a skill the swapped hands give has charges).
    private static bool Own(MainPlayer player, SkillId skill) =>
        player.Skills.TryGetValue(skill, out var points) && points.Learned > 0;

    /// <summary>True when one of <paramref name="owned"/> (worn, on the swap, carried or stashed) holds charges of <paramref name="curse"/>.</summary>
    public static bool Holds(IEnumerable<Item> owned, SkillId curse)
    {
        ArgumentNullException.ThrowIfNull(owned);
        return owned.Any(i => WeaponSkills.ChargesOf(i, curse) is { Charges: > 0 });
    }

    // Those wanted that no weapon the character has holds charges of: worn (the swap's own hands too), carried or stashed.
    // (Counted without what is worn, the wand just put on the swap was missing the next minute: gold was farmed for a second one with the portal to the Arreat Summit
    // standing; run4540 20:05:12, 30 December 2026.)
    internal static IReadOnlyList<SkillId> Missing(CharacterProfile profile, MainPlayer player, Difficulty difficulty, IEnumerable<Item> items)
    {
        var has = items.Where(i => i.IsOwned || i.Location == ItemLocation.Equipped).ToList();
        return [.. WantedCharges(profile, player, difficulty).Where(c => !Holds(has, c))];
    }

    /// <summary>
    /// The weapon of <paramref name="goods"/> to buy for the swap: a one-handed weapon the character can wear with at least
    /// <see cref="MinCharges"/> charges of <paramref name="curse"/>, the most charges first, then the highest level; null
    /// for none.
    /// </summary>
    public static Item? ToBuy(GameDatabase data, IEnumerable<Item> goods, SkillId curse, Func<Item, bool> canWear)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(goods);
        ArgumentNullException.ThrowIfNull(canWear);
        return goods.Where(g => WeaponSkills.IsWeapon(data, g) && FitsTheSwap(g, curse) && canWear(g)
                                && WeaponSkills.ChargesOf(g, curse) is { Charges: >= MinCharges })
            .OrderByDescending(g => WeaponSkills.ChargesOf(g, curse)!.Value.Charges)
            .ThenByDescending(g => WeaponSkills.ChargesOf(g, curse)!.Value.Level)
            .FirstOrDefault();
    }

    /// <summary>
    /// The weapon to put on the swap's weapon hand for <paramref name="curse"/>, carried or stashed: one with charges of it the character can
    /// wear, when the swap holds none (the most charges first); null for none.
    /// </summary>
    public static Item? ToWear(GameDatabase data, IEnumerable<Item> items, SkillId curse, Func<Item, bool> canWear)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(canWear);
        var all = items.ToList();
        if (all.Any(i => WeaponSkills.IsOnSwap(i) && WeaponSkills.ChargesOf(i, curse) is { Charges: > 0 }))
            return null;
        // (Out of the stash too: a Bone Wand with 64 charges of Lower Resist lay in the shared stash, unused, through the Ancients' fights; run4539, 30 December 2026.)
        return all.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash && WeaponSkills.IsWeapon(data, i) && FitsTheSwap(i, curse) && canWear(i)
                              && WeaponSkills.ChargesOf(i, curse) is { Charges: > 0 })
            .MaxBy(i => WeaponSkills.ChargesOf(i, curse)!.Value.Charges);
    }

    /// <summary>
    /// True for a carried item their build keeps (not sold): a weapon with charges of a curse its immunity fallback casts that
    /// the character has no points in (the wand waiting for the swap).
    /// </summary>
    public static bool Keeps(CharacterProfile profile, MainPlayer player, Item item)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        return (profile.Immunity.Curses ?? []).Any(c => !Own(player, c) && WeaponSkills.ChargesOf(item, c) is { Charges: > 0 })
               || WeaponSkills.ChargesOf(item, SkillId.Teleport) is { Charges: > 0 } && WantedCharges(profile, player, Difficulty.Hell).Contains(SkillId.Teleport);
    }
}
