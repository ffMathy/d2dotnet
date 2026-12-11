using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the object and NPC clicks, the pick-up, the chests and shrines
// and the town trips they start (Interaction.ObjectInteractor, NpcInteractor, LootCollector with its DefaultPickupPolicy,
// ShrineUser, and Town.TownTripCheck) moved at stage 33, before what they ask of the SampleBot's rules: what an item is
// worth to her and her mercenary (Bot.Items.IsWorthPickingUp and SlotOf, ItemRules.IsLooseScroll: the Items stage), the
// belt's layout by what lies ahead (Shop.BeltLayout, the restock of the Town stage), gold farming's no-potion rule
// (Bot.NoPotions, the farm run's), the room made for a quest item (Bot.MakeRoomFor, the Items stage), the immunities
// (Bot.IsImmune, stage 34), the selling visit (TownChores.SellingVisit, the TownRoutine), the repairs worth a trip
// (Bot.RepairsAffordable, the RepairService) and the trail's screenshot (Bot.Proof). The SampleBot's Bot implements it;
// it goes when the last of these moves.

/// <summary>What the object and NPC clicks, the pick-up, the shrines and the town trips still borrow from the SampleBot's bot.</summary>
public interface ILegacyInteraction
{
    /// <summary>True when the item on the ground is worth picking up for her or her mercenary (supplies, gear, gold below enough).</summary>
    /// <param name="item">The item on the ground.</param>
    /// <param name="player">Her.</param>
    /// <param name="equipped">What she wears.</param>
    /// <param name="totalGold">Her gold, carried and stashed.</param>
    /// <param name="mercenary">Her mercenary, when one is about.</param>
    /// <param name="mercenaryWears">What the mercenary wears.</param>
    bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold, Monster? mercenary, IReadOnlyList<Item> mercenaryWears);

    /// <summary>True when the item is worn in some slot (a weapon, a piece of armour, a ring...).</summary>
    bool IsWearable(Item item);

    /// <summary>True for a scroll whose tome is carried and full: a picked-up one would only take a cell.</summary>
    bool IsLooseScroll(Item item, IEnumerable<Item> carried);

    /// <summary>What each of the belt's four columns is for, by what lies ahead.</summary>
    IReadOnlyList<PotionType> BeltLayout();

    /// <summary>True while gold farming: no potion bought or drunk, plain gear picked up to sell.</summary>
    bool NoPotions { get; }

    /// <summary>
    /// Drops carried items until an item of <paramref name="width"/> by <paramref name="height"/> fits (kept items too
    /// with <paramref name="dropKept"/>).
    /// </summary>
    Task MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken = default);

    /// <summary>True when none of her skills hurts <paramref name="monster"/>.</summary>
    bool IsImmune(MainPlayer player, Monster monster);

    /// <summary>The selling visit in town: the loot sold, nothing else.</summary>
    Task SellingVisitAsync(CancellationToken cancellationToken = default);

    /// <summary>True when a trip for repairs could pay for them (more gold than when the smith last did not repair).</summary>
    bool RepairsAffordable();

    /// <summary>A screenshot of the moment for the trail, named <paramref name="moment"/>.</summary>
    void Proof(string moment);
}
