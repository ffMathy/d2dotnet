using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The best outfit of all she has put on: what of it lies in the stash taken out, then each piece in an order the game allows
// (a ring's Strength before the sword it lets her hold, the weapon before the shield).
public sealed partial class GearWearer
{
    // A trip to the stash is worth what a runeword worth making is.
    private const double WorthTheStash = RunewordPlanner.WorthMaking;

    private async Task WearOutfitAsync(GameUi ui, OutfitPlanner outfits, CancellationToken cancellationToken)
    {
        var player = _roles.Player.Player();
        var items = _reader.ReadInventory().Items;
        var worn = outfits.Best(player, [.. items.Where(i => i.Location == ItemLocation.Equipped || Charm(i))]);
        var carried = outfits.Best(player, [.. items.Where(i => i.Location is ItemLocation.Equipped or ItemLocation.Inventory)]);
        var best = outfits.Best(player, items);
        if (best.Worth < carried.Worth + WorthTheStash)
            best = carried;
        var on = best.Pieces.Where(p => p.Location != ItemLocation.Equipped).ToList();
        if (on.Count == 0)
            return;
        var old = items.Where(i => i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i) && _rules.SlotOf(i) != GearSlot.None && !best.Holds(i.Id)).ToList();
        // (A two-handed weapon puts the shield down as well: with no room for it the game takes neither, "Could not wear
        // Claymore", 2026-12-14.)
        var shield = old.Find(o => _rules.SlotOf(o) == GearSlot.Shield);
        if (shield is not null && on.TrueForAll(p => _rules.SlotOf(p) != GearSlot.Shield) && best.OffHandWeapon is null
            && !HasRoomFor(shield, [.. Carried().Where(i => !best.Holds(i.Id))]))
        {
            Log(_logger, $"No room to put the {outfits.NameOf(shield)} down for the {outfits.NameOf(on[0])}: it stays on.");
            return;
        }

        Log(_logger, $"Better worn together: {outfits.Difference(worn, best)} (the outfit {best.Worth - worn.Worth:+0;-0}).");
        using var why = Reporter?.Because(outfits.Difference(worn, best));
        var stashed = on.Where(i => i.Location != ItemLocation.Inventory).ToList();
        if (stashed.Count > 0 && !await _stash.TakeAsync(stashed, "to wear", cancellationToken).ConfigureAwait(false))
            return;
        var claw = best.OffHandWeapon;
        foreach (var piece in on)
        {
            if (Carried().FirstOrDefault(i => i.Id == piece.Id) is not { } here)
                return;
            if (await WearAsync(ui, here, piece.Id == claw?.Id ? GearSlot.Shield : null, cancellationToken).ConfigureAwait(false))
                continue;
            // (Not tried again at every visit; what is best without it is put on at once, the old weapon back among it.)
            outfits.Refuse(piece.Id);
            Log(_logger, $"The {outfits.NameOf(piece)} could not be worn: the best without it.");
            await WearOutfitAsync(ui, outfits, cancellationToken).ConfigureAwait(false);
            return;
        }

        _roles.Proof.Proof(on.Count > 1 ? "a better outfit worn" : $"the {outfits.NameOf(on[0])} worn");

        // (With the bag laid out for it first, where that can be done: WearAsync.)
        bool HasRoomFor(Item item, IReadOnlyList<Item> others) => ItemGrid.SizeOf(item) is var (width, height)
            && (Mover is null ? InventoryPanel.FreePlace(others, width, height) is not null : Packing.ItemPacking.RoomInBag(others, width, height) is not null);

        bool Charm(Item item) => item.Location == ItemLocation.Inventory && _rules.SlotOf(item) == GearSlot.None;
    }
}
