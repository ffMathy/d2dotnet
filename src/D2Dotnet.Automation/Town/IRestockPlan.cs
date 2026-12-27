using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration (.claude/rules/roles-and-registration.md): what to buy, asked by the RestockService. The plan's questions are the
// old Shop's (the belt's layout, the potions wanted, the mana missing, the antidotes and thawings while a boss is ahead,
// the cube's rejuvenations), not RestockLines: the old purchase interleaves the buys with the gold and the room left after
// each, so the questions keep it as it was. ProfileRestockPlan is the default (today's numbers; the profile's belt, spares
// and UsesMana since stage 42).

/// <summary>What to buy: potions for the belt and spares, keys, antidotes and thawings before a boss that needs them.</summary>
/// <remarks>
/// Default <see cref="ProfileRestockPlan"/>, by the profile's
/// <see cref="D2Dotnet.Automation.Characters.BeltLayout"/> and the act ahead. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IRestockPlan"/></example>
public interface IRestockPlan
{
    /// <summary>How many healing potions to carry in the inventory besides the belt.</summary>
    int SpareHealing { get; }

    /// <summary>The healing potions carried besides the belt whatever room is left for loot, charms parked in the stash for them; 0: only beside the loot.</summary>
    int MinimumSpareHealing => 0;

    /// <summary>How many mana potions a caster carries in the inventory besides the belt.</summary>
    int SpareMana { get; }

    /// <summary>The mana potions a caster carries besides the belt even when the inventory is short of loot room.</summary>
    int MinimumSpareMana { get; }

    /// <summary>Keys carried at least: below it a stack is bought.</summary>
    int MinKeys { get; }

    /// <summary>The rejuvenation potions to carry (made in the Horadric Cube).</summary>
    int Rejuvenations { get; }

    /// <summary>True when the class lives on mana (spare mana potions, two mana columns).</summary>
    bool UsesMana(CharacterClass characterClass);

    /// <summary>The belt's free slots, and the spare healing potions to carry in the inventory.</summary>
    (int Belt, int Spare) PotionsWanted();

    /// <summary>A caster with gold for them whose mana columns are not full: a reason to shop.</summary>
    bool ManaMissing();

    /// <summary>Antidotes to carry.</summary>
    int Antidotes();

    /// <summary>Thawing potions to carry.</summary>
    int Thawings();

    /// <summary>What each of the belt's four columns is for.</summary>
    PotionType[] BeltLayout();

    /// <summary>The bottom potion of a column holding <paramref name="type"/> beyond what the layout plans for it, or null.</summary>
    Item? Surplus(Belt belt, PotionType type);

    /// <summary>Rejuvenations carried, in the belt and the inventory.</summary>
    int RejuvenationsCarried();

    /// <summary>A rejuvenation to make in the cube (and, with <paramref name="toBuy"/>, room to buy the potions for it).</summary>
    bool WantsCubeRejuvenation(bool toBuy = true);
}
