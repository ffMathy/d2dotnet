using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md, IStashPolicy): what the stash (Town.StashService, stage 38) asks of the
// item rules to choose what it keeps, what it gives back and what a better treasure replaces: the questions of the seam
// ILegacyItems, which goes. Departure from the plan's sketch (Decide(item, TownContext) -> StashDecision): the stash's
// choices (StoreTreasures, TakeUpgrades, SwapOutWorse, Worth) moved verbatim at stage 38 and ask these questions; a
// one-call decision would rewrite them, a behaviour change of its own. TownContext is L4, above the L3 stash.

/// <summary>What the stash asks of the item rules: what is a treasure, and of use to them or the mercenary.</summary>
/// <remarks>
/// Default <see cref="GearStashPolicy"/>, over the <see cref="GearEvaluator"/> and the <see cref="SellPolicy"/>.
/// Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IStashPolicy"/></example>
public interface IStashPolicy
{
    /// <summary>A unique or set item (never sold or dropped).</summary>
    bool IsTreasure(Item item);

    /// <summary>A charm (it works carried).</summary>
    bool IsCharm(Item item);

    /// <summary>True when the character would wear <paramref name="item"/> over what the character wears.</summary>
    bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped);

    /// <summary>True when the character would wear the broken <paramref name="item"/> once a smith has repaired it: it is carried to them, not stashed.</summary>
    bool IsWorthRepairing(Item item, MainPlayer player, IReadOnlyList<Item> equipped);

    /// <summary>True when the mercenary would wear <paramref name="item"/> over what they wear.</summary>
    bool IsMercenaryUpgrade(Item item, Monster mercenary, IReadOnlyList<Item> mercenaryWears);

    /// <summary>The slot the character wears <paramref name="item"/> in.</summary>
    GearSlot SlotOf(Item item);

    /// <summary>The slot the mercenary wears <paramref name="item"/> in.</summary>
    GearSlot MercenarySlotOf(Item item, MonsterId mercenary);

    /// <summary>What <paramref name="item"/> is worth to their class (null: nothing the character wears).</summary>
    double? Score(Item item, CharacterClass characterClass);

    /// <summary>What <paramref name="item"/> is worth to a mercenary (null: nothing they wear).</summary>
    double? MercenaryScore(Item item);
}

/// <summary>The stash's questions answered by the gear rules (<see cref="GearEvaluator"/>, <see cref="KeepPolicy"/>, <see cref="SellPolicy"/>).</summary>
public sealed class GearStashPolicy : IStashPolicy
{
    private readonly GearEvaluator _gear;
    private readonly SellPolicy _sell;

    /// <summary>The stash's questions over <paramref name="gear"/> and <paramref name="sell"/>.</summary>
    /// <param name="gear">What an item is worth to them and to the mercenary.</param>
    /// <param name="sell">What a charm is.</param>
    public GearStashPolicy(GearEvaluator gear, SellPolicy sell)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(sell);
        (_gear, _sell) = (gear, sell);
    }

    /// <inheritdoc />
    public bool IsTreasure(Item item) => KeepPolicy.IsTreasure(item);

    /// <inheritdoc />
    public bool IsCharm(Item item) => _sell.IsCharm(item);

    /// <inheritdoc />
    public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped) => _gear.IsUpgrade(item, player, equipped);

    /// <inheritdoc />
    public bool IsWorthRepairing(Item item, MainPlayer player, IReadOnlyList<Item> equipped) => _gear.IsWorthRepairing(item, player, equipped);

    /// <inheritdoc />
    public bool IsMercenaryUpgrade(Item item, Monster mercenary, IReadOnlyList<Item> mercenaryWears) =>
        _gear.IsMercenaryUpgrade(item, mercenary, mercenaryWears);

    /// <inheritdoc />
    public GearSlot SlotOf(Item item) => _gear.SlotOf(item);

    /// <inheritdoc />
    public GearSlot MercenarySlotOf(Item item, MonsterId mercenary) => _gear.MercenarySlotOf(item, mercenary);

    /// <inheritdoc />
    public double? Score(Item item, CharacterClass characterClass) => _gear.Score(item, characterClass);

    /// <inheritdoc />
    public double? MercenaryScore(Item item) => _gear.MercenaryScore(item);
}
