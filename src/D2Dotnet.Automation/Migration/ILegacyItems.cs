using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the stash (Town.StashService) moved at stage 38, before the
// item rules it asks what a treasure is worth and whom it is of use to (the SampleBot's ItemRules: Items.GearEvaluator
// and the keep and stash policies of stage 39). The SampleBot's Bot implements it over its ItemRules; it goes at stage 39.

/// <summary>What the stash still asks of the SampleBot's item rules.</summary>
public interface ILegacyItems
{
    /// <summary>A unique or set item (never sold or dropped).</summary>
    bool IsTreasure(Item item);

    /// <summary>A charm (it works carried).</summary>
    bool IsCharm(Item item);

    /// <summary>True when she would wear <paramref name="item"/> over what she wears.</summary>
    bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped);

    /// <summary>True when the mercenary would wear <paramref name="item"/> over what he wears.</summary>
    bool IsMercenaryUpgrade(Item item, Monster mercenary, IReadOnlyList<Item> mercenaryWears);

    /// <summary>The slot she wears <paramref name="item"/> in (the rules' Slot, as a number: only compared).</summary>
    int SlotOf(Item item);

    /// <summary>The slot the mercenary wears <paramref name="item"/> in (as a number: only compared).</summary>
    int MercenarySlotOf(Item item, MonsterId mercenary);

    /// <summary>What <paramref name="item"/> is worth to her class (null: nothing she wears).</summary>
    double? Score(Item item, CharacterClass characterClass);

    /// <summary>What <paramref name="item"/> is worth to a mercenary (null: nothing he wears).</summary>
    double? MercenaryScore(Item item);
}
