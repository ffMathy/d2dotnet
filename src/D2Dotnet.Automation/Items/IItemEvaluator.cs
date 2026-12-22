using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md): how good an item is for them, the questions the town, the loot and the
// runewords ask of the gear rules. The default is GearEvaluator (the SampleBot's ItemRules, moved). Departure from the
// plan's sketch (Score(item, EquipTarget)): the old questions, with the player and what the character wears passed in, as every
// caller asks them today; an EquipTarget form waits for the profile (stage 40), whose needs replace NeedsOf.

/// <summary>How good an item is for them: its slot, whether the character can wear it, its worth and what it adds to their set.</summary>
/// <remarks>
/// Default <see cref="GearEvaluator"/>, by the needs of the class's profile. One of your own, registered before
/// <c>AddD2Automation</c>, reaches what asks for the interface; the services that use more of the class keep the
/// library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IItemEvaluator"/></example>
public interface IItemEvaluator
{
    /// <summary>The slot an item is worn in; <see cref="GearSlot.None"/> for potions, scrolls, gems, charms...</summary>
    GearSlot SlotOf(Item item);

    /// <summary>True when the character meets the item's level, strength and dexterity.</summary>
    bool CanWear(MainPlayer player, Item item);

    /// <summary>How good the item is for the class on its own (null while it is not identified).</summary>
    double? Score(Item item, CharacterClass characterClass);

    /// <summary>What wearing the item adds to what is worn (negative: worse); null while it is not identified.</summary>
    double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped);

    /// <summary>True when the item can be worn and the worn set is clearly better with it.</summary>
    bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1);

    /// <summary>
    /// True when the item on the ground is worth picking up for them or their mercenary: supplies, gear to wear or sell, gold
    /// below enough.
    /// </summary>
    /// <param name="item">The item on the ground.</param>
    /// <param name="player">Them.</param>
    /// <param name="equipped">What the character wears.</param>
    /// <param name="totalGold">Their gold, carried and stashed.</param>
    /// <param name="mercenary">Their mercenary, when one is about.</param>
    /// <param name="mercenaryWears">What the mercenary wears.</param>
    /// <remarks>(Stage 69, step 13: the pick-up's question, was ILegacyInteraction.IsWorthPickingUp, the GearEvaluator's.)</remarks>
    bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold, Monster? mercenary = null,
        IReadOnlyList<Item>? mercenaryWears = null);

    /// <summary>
    /// True for a plain item that is the base of a runeword worth making: worth as much trouble as a rare one (the last free
    /// block of the inventory, a trip to town to sell).
    /// </summary>
    bool IsBase(Item item) => false;
}
