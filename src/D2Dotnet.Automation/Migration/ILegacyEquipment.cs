using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the quest weapon worn for a moment (Items.EquipmentService.Wield
// and its WieldScope) came at stage 53, before the inventory panel's clicks that swap the weapon (Act3.WearInHand and
// WearOldWeapon in the SampleBot's QuestsAct3.cs, over TownChores.SlotRects) move. The SampleBot's Bot implements it; it
// goes when the equipment's clicks move with the Items stage's EquipmentService.

/// <summary>What wearing a quest weapon still borrows from the SampleBot.</summary>
public interface ILegacyEquipment
{
    /// <summary>Her name (the old weapon is remembered per character).</summary>
    string CharacterName { get; }

    /// <summary>
    /// <paramref name="item"/> from the inventory into the weapon slot; what was there goes where it was. Returns the
    /// unit id of the weapon taken off (null when none was, or <paramref name="item"/> was already worn).
    /// </summary>
    Task<UnitId?> WearInHandAsync(ItemId item, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="old"/> (or, when it is not carried, the best weapon she carries) worn again instead of
    /// <paramref name="instead"/>, which goes to the inventory, or is dropped and left when it has no room. Nothing
    /// happens when <paramref name="instead"/> is not worn.
    /// </summary>
    Task WearOldWeaponAsync(ItemId instead, UnitId? old, CancellationToken cancellationToken = default);
}
