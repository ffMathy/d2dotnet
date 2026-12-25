using System.Collections.Immutable;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Items;

/// <summary>The item that Charsi's imbue (Tools of the Trade) is for.</summary>
/// <remarks>
/// Default <see cref="ImbueBases"/>: a plain item without sockets for the slot where a rare helps them most. Register one of
/// your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IImbueBases"/></example>
public interface IImbueBases
{
    /// <summary>The item to hand to Charsi, carried or else worn; null to leave the imbue waiting.</summary>
    Item? ForCharsi();

    /// <summary>The one of <paramref name="items"/> (a shop's goods, one on the ground) better for the imbue than what the character carries; null: none, or no imbue waits.</summary>
    Item? Best(IEnumerable<Item> items);
}

/// <summary>
/// The imbue's base while the reward waits: normal or superior, no sockets, one the character can wear now, for their head, hands,
/// waist or feet, where a rare is what the character would wear. A circlet first (no shop sells one; it alone there rolls skills as
/// amulets do); else the two slots whose worn items are worth least to them, the heaviest the character can wear. A belt only with
/// its four rows. Never in place of a runeword, never their weapon, never a runeword's base. (The reward keeps until one is found: the
/// item level is theirs plus four whatever the base's, so nothing is lost by waiting.)
/// </summary>
public sealed class ImbueBases : IImbueBases
{
    private static readonly ImmutableArray<GearSlot> Slots = [GearSlot.Head, GearSlot.Gloves, GearSlot.Belt, GearSlot.Feet];

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;
    private readonly Func<MainPlayer> _player;

    /// <summary>The imbue's bases.</summary>
    /// <param name="reader">The quest log, what the character wears and carries.</param>
    /// <param name="data">The item types (circlets).</param>
    /// <param name="gear">What the character can wear, in which slot, and what it is worth to them.</param>
    /// <param name="player">Them, read without a safe point.</param>
    public ImbueBases(GameReader reader, GameDatabase data, GearEvaluator gear, Func<MainPlayer> player)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(player);
        (_reader, _data, _gear, _player) = (reader, data, gear, player);
    }

    private bool Pending() => (_reader.ReadQuests().GetValueOrDefault(QuestId.Act1ToolsOfTheTrade) & QuestStatus.RewardPending) != 0;

    /// <summary>A normal or superior item without sockets: one Charsi's imbue takes.</summary>
    public static bool IsPlain(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsSocketed && item.GetStat(StatId.NumSockets) is null or 0;
    }

    /// <inheritdoc/>
    public Item? ForCharsi()
    {
        if (!Pending())
            return null;
        var items = _reader.ReadInventory().Items;
        // (Plain armour the character wears does too, as it did: it comes back rare and is worn again. Their weapon not: a staff's own
        // skills are lost. Nor their belt, which does not come off with the potions in it: counted on, nothing else was got for the imbue,
        // and it could not be collected; run4125 00:17:55, 26 December 2026.)
        return Carried(items)
            ?? items.Where(i => i.Location == ItemLocation.Equipped && Fits(i, _player()) && _gear.SlotOf(i) is not (GearSlot.Weapon or GearSlot.Belt))
                .MinBy(i => _gear.SlotOf(i) == GearSlot.Torso ? 0 : 1);
    }

    /// <inheritdoc/>
    public Item? Best(IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        // (The item first, the quest log after: every item on the ground is asked.)
        var character = _player();
        var fitting = items.Where(i => Fits(i, character)).ToList();
        if (fitting.Count == 0 || !Pending())
            return null;
        var own = _reader.ReadInventory().Items;
        var carried = Carried(own) is { } has ? RankOf(has, character, own) : 0;
        return BestOf(fitting, character, own) is { } best && RankOf(best, character, own) > carried ? best : null;
    }

    private Item? Carried(IReadOnlyList<Item> items)
    {
        var character = _player();
        return BestOf(items.Where(i => i.Location == ItemLocation.Inventory && Fits(i, character)), character, items);
    }

    private Item? BestOf(IEnumerable<Item> items, MainPlayer character, IReadOnlyList<Item> own) =>
        items.Where(i => RankOf(i, character, own) > 0).OrderByDescending(i => RankOf(i, character, own)).ThenByDescending(i => i.Info?.MaxDefense ?? 0).FirstOrDefault();

    private bool Fits(Item item, MainPlayer character) =>
        IsPlain(item) && !item.IsQuestItem && _gear.SlotOf(item) != GearSlot.None && _gear.CanWear(character, item) && !_gear.IsBase(item);

    private bool IsCirclet(Item item) => item.TypeCode is { } type && _data.IsItemType(type, "circ");

    // (belts.txt: the Plated Belt and every exceptional and elite one have the four rows.)
    private static bool HasEveryRow(Item belt) => belt.Tier is ItemTier.Exceptional or ItemTier.Elite || belt.Info?.Code == "hbl";

    // 3: a circlet for a head that may change; 2 and 1: for the slot worth least to them as worn, and the next; 0: not for the imbue.
    private int RankOf(Item item, MainPlayer character, IReadOnlyList<Item> own)
    {
        var worn = own.Where(i => i.Location == ItemLocation.Equipped).ToList();
        bool Changes(GearSlot slot) => worn.TrueForAll(w => _gear.SlotOf(w) != slot || !w.IsRuneword);
        var slot = _gear.SlotOf(item);
        if (!Slots.Contains(slot) || !Changes(slot))
            return 0;
        if (IsCirclet(item))
            return worn.Exists(w => _gear.SlotOf(w) == slot && w.Quality == ItemQuality.Unique) ? 0 : 3;
        if (slot == GearSlot.Belt && !HasEveryRow(item))
            return 0;
        double Worth(GearSlot s) => worn.Where(w => _gear.SlotOf(w) == s).Select(w => _gear.Score(w, character.Class) ?? 0).DefaultIfEmpty(double.MinValue).Max();
        var least = Slots.Where(Changes).OrderBy(Worth).Take(2).ToList();
        return least.IndexOf(slot) is >= 0 and var at ? 2 - at : 0;
    }
}
