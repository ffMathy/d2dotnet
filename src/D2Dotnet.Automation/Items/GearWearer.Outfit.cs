using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The best outfit of all the character has put on: what of it lies in the stash taken out, then each piece in an order the game allows
// (a ring's Strength before the sword it lets them hold, the weapon before the shield).
public sealed partial class GearWearer
{
    // A trip to the stash is worth what a runeword worth making is.
    private const double WorthTheStash = RunewordPlanner.WorthMaking;

    // What lies on the weapon swap without a curse's charges into the bag, to be weighed with the rest: nothing is fought with there.
    // (The Spirit sword's shield stayed there when the wand had been in the character's hands by mistake, and no outfit counted it; run4541-4542, 30 December 2026.)
    private async Task OffTheSwapAsync(GameUi ui, OutfitPlanner outfits, CancellationToken cancellationToken)
    {
        var player = _roles.Player.Player();
        var curses = SwapCurses.WantedCharges(_profiles.For(player), player, _rules.Difficulty);
        List<Item> Left() => [.. Equipped().Where(i => WeaponSkills.IsOnSwap(i) && !curses.Any(c => WeaponSkills.ChargesOf(i, c) is { Charges: > 0 }))];
        // (Their own weapons on the swap, the lesser in hand: one press of the key, which asks for no room. The Spirit sword and shield lay there, the bag had no room for them, and a
        // dagger and a lesser shield were put on beside them; run4660 09:11:46-09:11:55, 2 January 2027.)
        if (Left().Count > 0 && outfits.IsBetterInOtherHands(player, _reader.ReadInventory().Items) && await SwapHandsAsync(cancellationToken).ConfigureAwait(false))
        {
            _weapons.Forget();
            Log(_logger, "Their better weapons were on the weapon swap: in hand again.");
        }

        var left = Left();
        if (left.Count == 0 || !await MakeRoomAsync(ui, left, [], () => Fits(Carried(), left), cancellationToken).ConfigureAwait(false))
            return;
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await SwapHandsAsync(cancellationToken).ConfigureAwait(false))
            return;
        foreach (var piece in left)
        {
            // (Its place made before it is lifted: room enough by the count and none in one piece, the shield with 48 to all resistances was laid on the ground in Harrogath;
            // run4543 20:42:28, 30 December 2026.)
            var (width, height) = ItemGrid.SizeOf(piece);
            if (InventoryPanel.FreePlace(Carried(), width, height) is null
                && (Mover is not { } mover || await mover.RoomInBagAsync(ui, width, height, cancellationToken).ConfigureAwait(false) is null))
                continue;
            var rect = QuestWeapons.SlotRects[piece.Position.X == WeaponSkills.SwapWeaponHand ? GearSlot.Weapon : GearSlot.Shield];
            ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            if (!await WaitAsync(() => OnCursor()?.Id == piece.Id, 2, cancellationToken).ConfigureAwait(false))
                continue;
            await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
            Log(_logger, $"The {piece.Quality} {piece.Class} taken off the weapon swap, to be weighed with the rest.");
        }

        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await SwapHandsAsync(cancellationToken).ConfigureAwait(false);
        _weapons.Forget();
    }

    private async Task WearOutfitAsync(GameUi ui, OutfitPlanner outfits, CancellationToken cancellationToken)
    {
        await OffTheSwapAsync(ui, outfits, cancellationToken).ConfigureAwait(false);
        var player = _roles.Player.Player();
        var items = _reader.ReadInventory().Items;
        // The charms by whose Strength or Dexterity something better can be worn come out of the stash first, and what they let be worn is put on in the same visit.
        // (Taken by the choice of charms, which comes after it, they had Kessra go farming with 43 Dexterity and the Spirit sword still in the stash; run4537 19:40:09, 30 December 2026.)
        if (_rules.ResistWorthKnown?.Invoke(player) != false
            && outfits.CharmsHoldingUp(player, items).Where(c => c.Location != ItemLocation.Inventory).ToList() is { Count: > 0 } charms
            && await MakeRoomAsync(ui, charms, [], () => FitAll(Carried(), charms), cancellationToken).ConfigureAwait(false)
            && await _bus.InvokeAsync<bool>(new TakeFromStash(charms, "with it something better can be worn"), cancellationToken).ConfigureAwait(false))
        {
            player = _roles.Player.Player();
            items = _reader.ReadInventory().Items;
        }

        var worn = outfits.Best(player, [.. items.Where(i => i.Location == ItemLocation.Equipped || Charm(i))]);
        var carried = outfits.Best(player, [.. items.Where(i => i.Location is ItemLocation.Equipped or ItemLocation.Inventory)]);
        var best = outfits.Best(player, items);
        // (Nothing out of the stash while what this act does to them is still worked out: StashService.GearWeighed.)
        if (_rules.ResistWorthKnown?.Invoke(player) == false || best.Worth < carried.Worth + WorthTheStash)
            best = carried;
        var on = best.Pieces.Where(p => p.Location != ItemLocation.Equipped).ToList();
        if (on.Count == 0)
            return;
        // (What lies in the stash needs a place in the bag first. 2026-12-14: the character came to town because the bag was full, so that
        // neither the sword nor the shield found one, and the outfit was told, and left, at every visit: run 2712, three times.)
        _group = best.Pieces.Select(p => p.Id).ToHashSet();
        var stashed = on.Where(i => i.Location != ItemLocation.Inventory).ToList();
        if (stashed.Count > 0 && !await MakeRoomAsync(ui, stashed, [], () => FitAll(Carried(), stashed), cancellationToken).ConfigureAwait(false))
        {
            (best, stashed) = (carried, []);
            _group = best.Pieces.Select(p => p.Id).ToHashSet();
            on = best.Pieces.Where(p => p.Location != ItemLocation.Equipped).ToList();
            if (on.Count == 0)
                return;
        }

        var old = items.Where(i => i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i) && _rules.SlotOf(i) != GearSlot.None && !best.Holds(i.Id)).ToList();
        // (A two-handed weapon puts the shield down as well: with no room for it the game takes neither, "Could not wear
        // Claymore", 2026-12-14: the bag is cleared for it, as for any other.)
        var shield = old.Find(o => _rules.SlotOf(o) == GearSlot.Shield);
        if (shield is not null && on.TrueForAll(p => _rules.SlotOf(p) != GearSlot.Shield) && best.OffHandWeapon is null
            && !await MakeRoomAsync(ui, on, [shield], () => Fits([.. Carried().Where(i => !best.Holds(i.Id))], [shield]), cancellationToken).ConfigureAwait(false))
            return;
        // (Told once it is in their bag: what stays in the stash is not worn.)
        if (stashed.Count > 0 && !await _bus.InvokeAsync<bool>(new TakeFromStash(stashed, "to wear"), cancellationToken).ConfigureAwait(false))
            return;

        Log(_logger, $"Better worn together: {outfits.Difference(worn, best)} (the outfit {best.Worth - worn.Worth:+0;-0}).");
        using var why = Reporter?.Because(outfits.Difference(worn, best));
        var claw = best.OffHandWeapon;
        foreach (var piece in on)
        {
            if (Carried().FirstOrDefault(i => i.Id == piece.Id) is not { } here)
                return;
            if (await WearAsync(ui, here, piece.Id == claw?.Id ? GearSlot.Shield : null, best.Pieces.Select(p => p.Id).ToHashSet(), cancellationToken).ConfigureAwait(false))
                continue;
            // (Not tried again at every visit; what is best without it is put on at once, the old weapon back among it.)
            outfits.Refuse(piece.Id);
            Log(_logger, $"The {outfits.NameOf(piece)} could not be worn: the best without it.");
            await WearOutfitAsync(ui, outfits, cancellationToken).ConfigureAwait(false);
            return;
        }

        _roles.Proof.Proof(on.Count > 1 ? "a better outfit worn" : $"the {outfits.NameOf(on[0])} worn");

        bool Charm(Item item) => item.Location == ItemLocation.Inventory && _rules.SlotOf(item) == GearSlot.None;
    }
}
