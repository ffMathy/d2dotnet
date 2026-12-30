using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 47 of the architecture's migration: the Amazon's bows and javelins. A skill names the weapon it is cast with
// (skills.txt's itypea and etypea columns: Fire Arrow and Exploding Arrow a missile weapon, Poison Javelin and Lightning
// Fury a javelin, Charged Strike a spear, Bash and Zeal a melee weapon); a bow shoots the ammunition its type names
// (itemtypes.txt's Shoots: a quiver of arrows, worn in the other hand). Read from the game's tables, so any class's skill
// (a Barbarian's Double Throw, an Assassin's claws) is told the same way, without a hand table.

/// <summary>
/// Which of their skills the weapon in their hands can cast: a skill that names a weapon type needs a weapon of that type
/// (and, for a bow, a quiver with arrows; for javelins, some left to throw).
/// </summary>
public sealed class WeaponSkills
{
    /// <summary>The body location of the weapon hand (bodylocs.txt's <c>rarm</c>), as an equipped item's X reads.</summary>
    public const int WeaponHand = 4;

    /// <summary>The body location of the other hand (<c>larm</c>: a shield, a quiver).</summary>
    public const int OtherHand = 5;

    /// <summary>The body location of the weapon swap's weapon hand (D2R's second set of hands).</summary>
    public const int SwapWeaponHand = 11;

    /// <summary>The body location of the weapon swap's other hand.</summary>
    public const int SwapOtherHand = 12;

    private readonly GameDatabase _data;
    private readonly Func<IReadOnlyList<Item>> _equipped;
    private readonly TimeProvider _time;
    private IReadOnlyList<Item>? _worn;
    private DateTimeOffset _readAt;

    /// <summary>The weapon's fit, the worn items read through <paramref name="equipped"/> (at most once a second).</summary>
    /// <param name="data">The skills' and item types' tables.</param>
    /// <param name="equipped">The items the character wears (any order; the swap's are left out here).</param>
    /// <param name="time">The clock of the read's second (the system's when null).</param>
    public WeaponSkills(GameDatabase data, Func<IReadOnlyList<Item>> equipped, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(equipped);
        (_data, _equipped, _time) = (data, equipped, time ?? TimeProvider.System);
    }

    /// <summary>
    /// True when the weapon the character wears now can cast <paramref name="skill"/> (always for a skill that names no weapon: a
    /// spell, a shout). The worn items are read at most once a second (a weapon changes in town only).
    /// </summary>
    public bool CanCast(SkillId skill)
    {
        return WeaponsFor(_data, skill).Count == 0 || CanCast(_data, skill, Worn());
    }

    /// <summary>
    /// True when the weapon <paramref name="player"/> wears now shoots on its own, with no skill: a bow or a crossbow with ammunition left,
    /// whose Strength and Dexterity the character has.
    /// </summary>
    // (Worn on without them it hangs in the hand, red, and does nothing: the Leadcrow, 27 Dexterity, when new boots took 3 of the
    // character's away; run3984, 24 December 2026.)
    internal bool Shoots(MainPlayer player)
    {
        var worn = Worn();
        return AmmunitionWorn(_data, worn) is { } quiver && Left(quiver) > 0 && WeaponOf(_data, worn) is { IsBroken: false } weapon
               && (player.GetStat(StatId.Strength) ?? 0) >= GearEvaluator.RequiredStrength(weapon)
               && (player.GetStat(StatId.Dexterity) ?? 0) >= GearEvaluator.RequiredDexterity(weapon);
    }

    private IReadOnlyList<Item> Worn()
    {
        var now = _time.GetUtcNow();
        if (_worn is null || now - _readAt > TimeSpan.FromSeconds(1))
            (_worn, _readAt) = (_equipped(), now);
        return _worn;
    }

    /// <summary>Forgets the worn items read (a weapon was just put on or taken off).</summary>
    public void Forget() => _worn = null;

    /// <summary>The item types the weapon must be of to cast <paramref name="skill"/>; empty when any weapon, or none, will do.</summary>
    public static IReadOnlyList<string> WeaponsFor(GameDatabase data, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Skills.Find(skill)?.Weapons ?? [];
    }

    /// <summary>True for an item worn in one of the weapon swap's hands (not the hands the character fights with now).</summary>
    public static bool IsOnSwap(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Location == ItemLocation.Equipped && item.Position.X is SwapWeaponHand or SwapOtherHand;
    }

    /// <summary>The items worn in their hands now (the weapon, and a shield or a quiver).</summary>
    public static IEnumerable<Item> InHands(IEnumerable<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(equipped);
        return equipped.Where(i => i.Location == ItemLocation.Equipped && i.Position.X is WeaponHand or OtherHand);
    }

    /// <summary>The weapon in their hands, or none.</summary>
    public static Item? WeaponOf(GameDatabase data, IEnumerable<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(data);
        return InHands(equipped).FirstOrDefault(i => IsWeapon(data, i));
    }

    /// <summary>True for a weapon (itemtypes.txt's <c>weap</c> and its kinds).</summary>
    public static bool IsWeapon(GameDatabase data, Item item)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(item);
        return item.TypeCode is { } type && data.IsItemType(type, "weap");
    }

    /// <summary>True when <paramref name="weapon"/> is of a type <paramref name="skill"/> is cast with (its kind is enough: a javelin is a spear).</summary>
    public static bool Fits(GameDatabase data, SkillId skill, Item weapon)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(weapon);
        if (data.Skills.Find(skill) is not { } info || info.Weapons.Count == 0)
            return true;
        return weapon.TypeCode is { } type
               && info.Weapons.Any(w => data.IsItemType(type, w))
               && !info.ExcludedWeapons.Any(e => data.IsItemType(type, e));
    }

    /// <summary>
    /// The type of ammunition <paramref name="weapon"/> shoots (a bow's quiver, <c>bowq</c>; its kinds' too: an Amazon bow
    /// is a bow), or null for a weapon that shoots none.
    /// </summary>
    public static string? AmmunitionOf(GameDatabase data, Item weapon)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(weapon);
        return weapon.TypeCode is { } type ? AmmunitionOf(data, type) : null;
    }

    /// <summary>The type of ammunition a weapon of item type <paramref name="type"/> shoots, or null for one that shoots none.</summary>
    public static string? AmmunitionOf(GameDatabase data, string type)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(type);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(type);
        while (pending.TryPop(out var code))
        {
            if (code.Length == 0 || !seen.Add(code) || data.ItemTypes.Find(code) is not { } info)
                continue;
            if (info.Shoots.Length > 0)
                return info.Shoots;
            pending.Push(info.Equiv1);
            pending.Push(info.Equiv2);
        }

        return null;
    }

    /// <summary>
    /// Of the weapon types <paramref name="wanted"/>, those the character can shoot with: a type that shoots no ammunition, or one
    /// whose ammunition the character owns (carried, worn, in a stash or the cube). A bow without arrows shoots nothing: Sereth wore
    /// their first bow with 26 gold, no arrows and none the character could buy, swung it at Fallen for nothing, earned nothing and
    /// fled game after game (run3731-run3733, 20 December 2026); without arrows the javelins the character had are worth more.
    /// </summary>
    public static IReadOnlyList<string> Shootable(GameDatabase data, IReadOnlyList<string> wanted, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(items);
        var owned = items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Equipped or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Cube).ToList();
        bool Owns(string ammunition) => owned.Any(i => i.TypeCode is { } type && data.IsItemType(type, ammunition));
        var shootable = new List<string>();
        foreach (var wantedType in wanted)
        {
            if (AmmunitionOf(data, wantedType) is { } ammunition)
            {
                if (Owns(ammunition))
                    shootable.Add(wantedType);
                continue;
            }

            // A type that holds weapons of their own ammunition ("miss": bows and crossbows, Exploding Arrow's): only those
            // whose ammunition the character owns. (Their Edge Light Crossbow went on for a Zephyr bow with no bolts owned, the arrows came
            // off, and the character "can't" for 3 minutes in the River of Flame, run3775 11:00:48-11:03:35, 21 December 2026.)
            var shooters = data.ItemTypes.Where(t => t.Shoots.Length > 0 && t.Code != wantedType && data.IsItemType(t.Code, wantedType)).ToList();
            if (shooters.Count == 0 || shooters.All(t => Owns(t.Shoots)))
                shootable.Add(wantedType);
            else
                shootable.AddRange(shooters.Where(t => Owns(t.Shoots)).Select(t => t.Code));
        }

        return shootable;
    }

    /// <summary>
    /// The ammunition to buy for a weapon of the types <paramref name="wanted"/> the character owns but does not wear, when the character owns no
    /// ammunition for it (so the outfit does not wear it yet: <see cref="Shootable"/>); null when none is wanted.
    /// </summary>
    public static ItemId? AmmunitionForOwned(GameDatabase data, IReadOnlyList<string> wanted, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(items);
        var shootable = Shootable(data, wanted, items);
        foreach (var weapon in items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Equipped))
        {
            if (weapon.TypeCode is not { } type || !wanted.Any(t => data.IsItemType(type, t)) || shootable.Any(t => data.IsItemType(type, t)))
                continue;
            if (AmmunitionOf(data, weapon) is { } ammunition)
                return data.IsItemType(ItemTypeCode.CrossbowQuiver, ammunition) ? ItemId.Bolts : ItemId.Arrows;
        }

        return null;
    }

    /// <summary>The ammunition worn with the weapon (a quiver in the other hand), or none.</summary>
    public static Item? AmmunitionWorn(GameDatabase data, IEnumerable<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(data);
        var hands = InHands(equipped).ToList();
        if (hands.FirstOrDefault(i => IsWeapon(data, i)) is not { } weapon || AmmunitionOf(data, weapon) is not { } ammunition)
            return null;
        return hands.FirstOrDefault(i => i.TypeCode is { } type && data.IsItemType(type, ammunition));
    }

    /// <summary>
    /// True when the worn weapon can cast <paramref name="skill"/>: a skill that names no weapon always; else a weapon of
    /// its type in their hands, with ammunition left when it shoots some (a quiver with arrows) and throws left when it is
    /// thrown (javelins).
    /// </summary>
    public static bool CanCast(GameDatabase data, SkillId skill, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(equipped);
        if (WeaponsFor(data, skill).Count == 0)
            return true;
        if (WeaponOf(data, equipped) is not { } weapon || !Fits(data, skill, weapon))
            return false;
        if (AmmunitionOf(data, weapon) is not null)
            return AmmunitionWorn(data, equipped) is { } quiver && Left(quiver) > 0;
        return weapon.TypeCode is not { } type || !data.IsItemType(type, "thro") || Left(weapon) > 0;
    }

    /// <summary>What is left of a stack (a quiver's arrows, a javelin's throws): its quantity, 0 for an empty one, 1 for an item that does not stack.</summary>
    // (The game keeps no quantity at all for a stack thrown to its last: read as 1, a Short Spear with nothing left was "thrown" at Ghosts for two minutes, no mana
    // spent, never repaired and the spare in the bag left there; run4172 13:52:40-13:54:41, 26 December 2026.)
    public static int Left(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.GetStat(StatId.Quantity) ?? (item.Info is { MaxStack: > 0 } ? 0 : 1);
    }

    /// <summary>
    /// The share of a stack left, 0 to 1 (its quantity over the most it holds: <see cref="ItemInfo.MaxStack"/>); 1 for an
    /// item that does not stack.
    /// </summary>
    public static double ShareLeft(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Info is { MaxStack: > 0 } info ? Math.Clamp(Left(item) / (double)info.MaxStack, 0, 1) : 1;
    }

    // ---- The ammunition (a bow's quiver) and the throws (javelins) ----

    /// <summary>The share left of a worn quiver from which a fuller carried one is put on instead.</summary>
    public const double AmmunitionLow = 0.25;

    /// <summary>The spare stacks of ammunition carried for a bow (bought when fewer).</summary>
    public const int SpareAmmunition = 1;

    /// <summary>
    /// The carried ammunition to put in their other hand: the fullest stack of the type their worn weapon shoots, when the character
    /// wears none or what the character wears is low (under <see cref="AmmunitionLow"/>) and the carried one has more; null for
    /// none, or for a weapon that shoots none.
    /// </summary>
    public static Item? AmmunitionToWear(GameDatabase data, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        if (WeaponOf(data, items) is not { } weapon || AmmunitionOf(data, weapon) is not { } type)
            return null;
        var worn = AmmunitionWorn(data, items);
        if (worn is not null && ShareLeft(worn) >= AmmunitionLow)
            return null;
        return items.Where(i => i.Location == ItemLocation.Inventory && i.TypeCode is { } t && data.IsItemType(t, type)
                                && Left(i) > (worn is null ? 0 : Left(worn)))
            .MaxBy(Left);
    }

    /// <summary>
    /// The base item of the ammunition to buy for their worn weapon (a bow's <see cref="ItemId.Arrows"/>, a crossbow's
    /// <see cref="ItemId.Bolts"/>) while fewer than <see cref="SpareAmmunition"/> spare stacks are carried (or none is
    /// worn); null for a weapon that shoots none, or enough carried.
    /// </summary>
    public static ItemId? AmmunitionToBuy(GameDatabase data, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        if (WeaponOf(data, items) is not { } weapon || AmmunitionOf(data, weapon) is not { } type)
            return null;
        var spares = items.Count(i => i.Location == ItemLocation.Inventory && i.TypeCode is { } t && data.IsItemType(t, type));
        var worn = AmmunitionWorn(data, items) is not null;
        if (spares >= SpareAmmunition && worn)
            return null;
        // (misc.txt's ammunition: the type a stack is of; arrows for a bow's quiver, bolts for a crossbow's.)
        return data.IsItemType(ItemTypeCode.CrossbowQuiver, type) ? ItemId.Bolts : ItemId.Arrows;
    }

    /// <summary>
    /// The share of throws left in the thrown weapon in their hands (javelins), 0 to 1; 1 without one. The smith's repair
    /// fills them again, as it mends durability.
    /// </summary>
    public static double ThrowsLeft(GameDatabase data, IEnumerable<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(data);
        return InHands(equipped).Where(i => IsThrown(data, i))
            .Select(ShareLeft).DefaultIfEmpty(1).Min();
    }

    /// <summary>True for a weapon thrown from a stack (javelins, throwing axes and knives).</summary>
    public static bool IsThrown(GameDatabase data, Item item)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(item);
        return item.TypeCode is { } type && data.IsItemType(type, "thro") && data.IsItemType(type, "weap");
    }

    // (A plain stack is gone from the hand with its last throw, a magic one stays there spent: Sereth threw nothing at a champion Arach for 30 s with three
    // javelins in the bag, run4175 14:23:37-14:24:09, 26 December 2026.)
    /// <summary>
    /// The carried stack to throw from once the one in their hands runs out: the fullest one of its kind (any javelins for javelins) with more
    /// left than it that <paramref name="canWear"/> allows; with no weapon in hand the fullest one of the kinds <paramref name="wanted"/>. Null for none, or with
    /// another weapon in hand.
    /// </summary>
    /// <param name="data">The item types.</param>
    /// <param name="items">What the character wears and carries.</param>
    /// <param name="canWear">Whether the character can wear an item.</param>
    /// <param name="wanted">The weapon types their attack asks for.</param>
    public static Item? SpareThrows(GameDatabase data, IReadOnlyList<Item> items, Func<Item, bool> canWear, IReadOnlyList<string> wanted)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(canWear);
        ArgumentNullException.ThrowIfNull(wanted);
        var worn = WeaponOf(data, items.Where(i => i.Location == ItemLocation.Equipped));
        return items.Where(i => i.Location == ItemLocation.Inventory && i.IsIdentified && IsThrown(data, i) && Left(i) > (worn is null ? 0 : Left(worn))
            && (worn is null ? wanted.Any(t => data.IsItemType(i.TypeCode!, t)) : SameThrown(data, i, worn)) && canWear(i)).MaxBy(Left);
    }

    /// <summary>
    /// Whether the <paramref name="spare"/> stack is worth taking in hand for the one <paramref name="worn"/>: twice its throws at least, or none left in it.
    /// </summary>
    // (Two stacks near their end, 21 throws and 20, changed places four times in 38 s, the inventory opened for each; run4178 15:23:40-15:24:18, 26 December 2026.)
    public static bool WorthTaking(Item spare, Item? worn)
    {
        ArgumentNullException.ThrowIfNull(spare);
        return Left(spare) > 0 && (worn is null || Left(spare) >= 2 * Left(worn));
    }

    private static bool SameThrown(GameDatabase data, Item one, Item other) => IsThrown(data, one) && IsThrown(data, other)
        && (data.IsItemType(one.TypeCode!, other.TypeCode!) || data.IsItemType(other.TypeCode!, one.TypeCode!));

    /// <summary>
    /// True for a carried item their weapon needs kept (not sold): a stack of the ammunition the bow the character wears or carries
    /// shoots, or a spare stack of the thrown weapon in their hands.
    /// </summary>
    public static bool Keeps(GameDatabase data, IReadOnlyList<Item> items, Item item)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(item);
        if (item.TypeCode is not { } type)
            return false;
        // (With no weapon in hand, one to take up: a plain stack goes from the hand with its last throw.)
        if (IsThrown(data, item) && WeaponOf(data, items.Where(i => i.Location == ItemLocation.Equipped)) is var worn && worn?.Id != item.Id && (worn is null || SameThrown(data, item, worn)))
            return Left(item) > 0 && items.Count(i => i.Location != ItemLocation.Equipped && i.Id != item.Id && SameThrown(data, i, worn ?? item)
                && (Left(i) > Left(item) || Left(i) == Left(item) && i.Id.Value > item.Id.Value)) < SpareThrownStacks;
        if (!items.Where(i => i.Location is ItemLocation.Equipped or ItemLocation.Inventory && !IsOnSwap(i) && IsWeapon(data, i))
                .Select(w => AmmunitionOf(data, w)).OfType<string>().Any(a => data.IsItemType(type, a)))
            return false;
        // Of the spare stacks of it (not the one worn), only the fullest SpareQuivers.
        return items.Where(i => i.Location != ItemLocation.Equipped && i.TypeCode is { } other && data.IsItemType(other, type)
                                && data.IsItemType(type, other) && i.Id != item.Id)
            .Count(i => (i.GetStat(StatId.Quantity) ?? 0, i.Id.Value) is var them && (item.GetStat(StatId.Quantity) ?? 0, item.Id.Value) is var it
                        && (them.Item1 > it.Item1 || (them.Item1 == it.Item1 && them.Item2 > it.Item2))) < SpareQuivers;
    }

    /// <summary>The spare stacks of their ammunition kept beside the one worn: the fullest ones; the rest are sold.</summary>
    // (Every stack was kept: Sereth carried six quivers of bolts, twelve cells, and found no room for a Magic Cap from the
    // stash nor for antidotes, run3744 23:18:59, 20 December 2026. Two spare quivers last a day of their shooting.)
    public const int SpareQuivers = 2;

    /// <summary>The spare stacks of the thrown weapon in their hands kept beside it: the fullest one.</summary>
    // (Three or four cells each; the smith fills the one in hand at every visit.)
    public const int SpareThrownStacks = 1;

    /// <summary>The share of throws left from which the smith fills a stack again on a visit to town: a trip from the field later costs more.</summary>
    public const double RefillThrowsBelow = 0.9;

    /// <summary>True when an item with charges of a skill holds fewer than its most: a smith's repair fills them, for gold.</summary>
    internal static bool HasSpentCharges(Item item) =>
        item.Stats.Concat(item.BaseStats).Any(s => s.Id == StatId.ItemChargedSkill && (s.Value & 0xFF) < (s.Value >> 8));

    /// <summary>
    /// The charges of <paramref name="skill"/> an item holds (a Wand of Lower Resistance's): the level they cast at and
    /// the charges left, or null for an item without them. (itemstatcost.txt's <c>item_charged_skill</c>: its layer is
    /// the skill shifted 6 bits with the level below, its value the charges left with the most it holds shifted 8 bits.)
    /// </summary>
    public static (int Level, int Charges)? ChargesOf(Item item, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var stat in item.Stats.Concat(item.BaseStats))
        {
            if (stat.Id == StatId.ItemChargedSkill && stat.Layer >> 6 == (int)skill)
                return (stat.Layer & 0x3F, stat.Value & 0xFF);
        }

        return null;
    }
}
