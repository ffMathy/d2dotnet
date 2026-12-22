using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// What a town visit needs of their gold: the smith's reserve and a full belt of the potions their difficulty's shops sell. The
/// one answer to "can the character afford to go on as the character is": gold below it buys them no potions, so nothing else (a mercenary brought
/// back) may take them below it, and gold is farmed when the character is under it.
/// </summary>
/// <param name="plan">Their belt's layout.</param>
/// <param name="reader">The item table's costs and their belt's rows.</param>
/// <param name="act">Which difficulty the character plays.</param>
/// <param name="costs">What their repairs cost, kept back for the next (none: nothing kept back).</param>
// (Run 3552, Hell: the mercenary brought back for 35,677 of their 44,649 gold; with 2,752 left, under the 3,000 the shops keep
// for repairs, no potion was bought, gold was farmed only under 1,000, and the character went to the Hellforge with no healing potion.)
public sealed class Upkeep(IRestockPlan plan, GameReader reader, IActMap act, RepairCosts? costs = null)
{
    /// <summary>Their gold, carried and stashed, that a town visit needs: the repair reserve and a belt of potions.</summary>
    public int Gold()
    {
        var rows = reader.ReadInventory().Belt.Rows;
        // (Without the item tables, a recorded or made-up game, the potions are not priced: the repair reserve alone.)
        var priced = reader.Database.GetTable("misc") is not null && reader.Database.GetTable("weapons") is not null;
        return (costs?.Reserve() ?? 0) + (priced ? plan.BeltLayout().Sum(type => rows * PotionCost(type, act.Act.Difficulty, id => reader.Database.Items.Find(id)?.Cost ?? 0)) : 0);
    }

    /// <summary>
    /// What one potion of <paramref name="type"/> costs at most in the shops of <paramref name="difficulty"/>: its table cost
    /// (misc.txt), of the strongest the shops there sell; none for rejuvenations, which no shop sells.
    /// </summary>
    /// <param name="type">The potion's kind.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="cost">The table's cost of an item.</param>
    // (Hell's shops sell Super potions, Nightmare's Greater ones and Normal's late acts plain ones; the character paid 450 to 500 for a
    // Super Healing and 900 to 1,000 for a Super Mana Potion, of table costs 500 and 1,000.)
    public static int PotionCost(PotionType type, Difficulty difficulty, Func<ItemId, int> cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return (type, difficulty) switch
        {
            (PotionType.Healing, Difficulty.Hell) => cost(ItemId.SuperHealingPotion),
            (PotionType.Healing, Difficulty.Nightmare) => cost(ItemId.GreaterHealingPotion),
            (PotionType.Healing, _) => cost(ItemId.HealingPotion),
            (PotionType.Mana, Difficulty.Hell) => cost(ItemId.SuperManaPotion),
            (PotionType.Mana, Difficulty.Nightmare) => cost(ItemId.GreaterManaPotion),
            (PotionType.Mana, _) => cost(ItemId.ManaPotion),
            _ => 0,
        };
    }
}
