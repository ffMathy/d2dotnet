using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Activities;

// Stage 69 (step 18) of the architecture's migration: the services the town visit's tasks call, which they reached through the
// SampleBot's Bot, handed to them together (as TownServiceRoles are to the town's services).

/// <summary>The services the tasks of a town visit call: the town's, the items', the belt, their corpse's gear, the quests' weapons.</summary>
public sealed class TownTaskRoles
{
    /// <summary>The services the tasks of a town visit call.</summary>
    /// <param name="repairs">The repairs at the smith, and what the last failed one left.</param>
    /// <param name="mercenaries">The mercenary: the hire, the resurrection, their gear.</param>
    /// <param name="baseHunter">The look over the shops and the hunt for runeword bases.</param>
    /// <param name="identifier">Identifying at Cain or with the tome.</param>
    /// <param name="bus">The commands' bus: treasures, runes and gems into the stash, upgrades out.</param>
    /// <param name="cubeUpgrades">Runes and gems combined in the cube with the stash full.</param>
    /// <param name="runewordCrafter">The runewords made in the bases carried.</param>
    /// <param name="restock">The town's purchases: potions, scrolls, keys, the cube's rejuvenations.</param>
    /// <param name="gold">Gold at the stash.</param>
    /// <param name="corpses">Their corpse, and the gear remembered for it.</param>
    /// <param name="runewords">The runewords their runes make.</param>
    /// <param name="loot">The quest items lying about picked up again.</param>
    /// <param name="belt">Potions moved from the inventory into the belt.</param>
    /// <param name="dialogs">An NPC's dialog or shop closed.</param>
    /// <param name="quests">The quests' services, for their own weapon after a quest (and whether the Compelling Orb is smashed).</param>
    /// <param name="wearer">Carried upgrades worn, a set's items, the wand on the weapon swap.</param>
    /// <param name="gearShopper">An empty slot filled from the smith's goods, their bow's arrows.</param>
    /// <param name="packer">What the character carries logged, packed, its keys merged, a block kept free.</param>
    /// <param name="beltStocker">The belt's potions bought when it runs short, its mana columns drunk empty.</param>
    /// <param name="seller">The visit's sale, and what is still unidentified identified and sold.</param>
    /// <param name="ends">Where the character is, their corpse in town, the close of a visit.</param>
    public TownTaskRoles(RepairService repairs, MercenaryService mercenaries, BaseHunter baseHunter, IdentifyService identifier, Wolverine.IMessageBus bus,
        CubeUpgrades cubeUpgrades, RunewordCrafter runewordCrafter, RestockService restock, GoldService gold, CorpseRecovery corpses,
        RunewordPlanner runewords, LootCollector loot, BeltRefiller belt, INpcDialogOpener dialogs, QuestServices quests,
        GearWearer wearer, GearShopper gearShopper,
        InventoryPacker packer, BeltStocker beltStocker,
        TownSeller seller,
        TownVisitEnds ends)
    {
        ArgumentNullException.ThrowIfNull(repairs);
        ArgumentNullException.ThrowIfNull(mercenaries);
        ArgumentNullException.ThrowIfNull(baseHunter);
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cubeUpgrades);
        ArgumentNullException.ThrowIfNull(runewordCrafter);
        ArgumentNullException.ThrowIfNull(restock);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(runewords);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(wearer);
        ArgumentNullException.ThrowIfNull(gearShopper);
        ArgumentNullException.ThrowIfNull(packer);
        ArgumentNullException.ThrowIfNull(beltStocker);
        ArgumentNullException.ThrowIfNull(seller);
        ArgumentNullException.ThrowIfNull(ends);
        (Repairs, Mercenaries, BaseHunter, Identifier, Bus, CubeUpgrades) = (repairs, mercenaries, baseHunter, identifier, bus, cubeUpgrades);
        (RunewordCrafter, Restock, Gold, Corpses, Runewords) = (runewordCrafter, restock, gold, corpses, runewords);
        (Loot, Belt, Dialogs, Quests) = (loot, belt, dialogs, quests);
        (Wearer, GearShopper) = (wearer, gearShopper);
        (Packer, BeltStocker) = (packer, beltStocker);
        Seller = seller;
        Ends = ends;
    }

    /// <summary>The crafts made in the Horadric Cube; null: none is.</summary>
    public ItemCrafter? Crafter { get; init; }

    /// <summary>The gambles made with gold to spare; null: the character never gambles.</summary>
    public GambleService? Gambler { get; init; }

    internal RepairService Repairs { get; }

    internal MercenaryService Mercenaries { get; }

    internal BaseHunter BaseHunter { get; }

    internal IdentifyService Identifier { get; }

    internal Wolverine.IMessageBus Bus { get; }

    internal CubeUpgrades CubeUpgrades { get; }

    internal RunewordCrafter RunewordCrafter { get; }

    internal RestockService Restock { get; }

    internal GoldService Gold { get; }

    internal CorpseRecovery Corpses { get; }

    internal RunewordPlanner Runewords { get; }

    internal LootCollector Loot { get; }

    internal BeltRefiller Belt { get; }

    internal INpcDialogOpener Dialogs { get; }

    internal QuestServices Quests { get; }

    internal GearWearer Wearer { get; }

    internal GearShopper GearShopper { get; }

    internal InventoryPacker Packer { get; }

    internal BeltStocker BeltStocker { get; }

    internal TownSeller Seller { get; }

    internal TownVisitEnds Ends { get; }
}
