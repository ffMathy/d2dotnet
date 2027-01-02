namespace D2Dotnet.Automation.Town;

// Stage 37 of the architecture's migration: the three town visits of the SampleBot's TownChores, step by step in exactly the
// order of TownChores.Run (the full visit and the quick one, TownChores.cs:35-188) and TownChores.SellingVisit, with the
// reasons the panel shows (Bot.Because) as they were. A step whose task changed something (an item bought or made, a
// set worn) runs its follow-ups (the upgrades worn, the mercenary geared), within the step's reason, as the old ifs did.
// Stage 69 (step 13): moved from Activities (L4) into Town (L3), verbatim, so the town's role ITownVisits can name the
// profile a visit runs (the town trips, L3, ask the selling visit through it; the town routine, L4, implements it).

/// <summary>The names of the town tasks the default profiles run, in the words of TownChores' methods.</summary>
public static class TownTaskNames
{
    /// <summary>Their corpse lying in town picked up (a run stopped while the character was dead).</summary>
    public const string PickUpCorpse = nameof(PickUpCorpse);

    /// <summary>What the character carries logged (for seeing why a shop sells them nothing).</summary>
    public const string LogCarried = nameof(LogCarried);

    /// <summary>Quest items left in the stash or cube taken out.</summary>
    public const string RecoverQuestItems = nameof(RecoverQuestItems);

    /// <summary>The runewords their runes make logged.</summary>
    public const string LogMakeableRunewords = nameof(LogMakeableRunewords);

    /// <summary>Unidentified items identified.</summary>
    public const string Identify = nameof(Identify);

    /// <summary>Unique and set items in the stash that are of use now taken out to be worn.</summary>
    public const string TakeStashedUpgrades = nameof(TakeStashedUpgrades);

    /// <summary>Their own weapon back once Khalim's Will smashed the orb.</summary>
    public const string WearOldWeapon = nameof(WearOldWeapon);

    /// <summary>Worn items repaired at the smith.</summary>
    public const string Repair = nameof(Repair);

    /// <summary>Carried items that beat what the character wears worn.</summary>
    public const string WearUpgrades = nameof(WearUpgrades);

    /// <summary>Set items that pay only together worn as a group.</summary>
    public const string WearSetGroup = nameof(WearSetGroup);

    /// <summary>Items that beat what the mercenary wears given to them.</summary>
    public const string GearMercenary = nameof(GearMercenary);

    /// <summary>Surplus low runes put three into the next in the cube.</summary>
    public const string CubeUpgrades = nameof(CubeUpgrades);

    /// <summary>Unique and set items of no use now kept in the stash.</summary>
    public const string StoreTreasures = nameof(StoreTreasures);

    /// <summary>What the character has no use for now put in the stash once the runewords are made, so that the character leaves with a clean bag (StashService.ClearBag).</summary>
    public const string ClearBag = nameof(ClearBag);

    /// <summary>Belt rows freed for healing potions.</summary>
    public const string FreeBeltForHealing = nameof(FreeBeltForHealing);

    /// <summary>The mercenary hired, or brought back, when they are gone.</summary>
    public const string HireMercenary = nameof(HireMercenary);

    /// <summary>The belt refilled from the potions carried.</summary>
    public const string RefillBelt = nameof(RefillBelt);

    /// <summary>Key stacks put together.</summary>
    public const string MergeKeys = nameof(MergeKeys);

    /// <summary>Loot of no use sold.</summary>
    public const string Sell = nameof(Sell);

    /// <summary>The NPC's dialog closed.</summary>
    public const string CloseDialog = nameof(CloseDialog);

    /// <summary>The mercenary brought back with the sale's gold, when the gold was what they lacked.</summary>
    public const string HireWithSaleGold = nameof(HireWithSaleGold);

    /// <summary>Empty gear slots filled from the smith's goods.</summary>
    public const string BuyMissingGear = nameof(BuyMissingGear);

    /// <summary>A better weapon bought by those whose attack swings theirs.</summary>
    public const string BuyBetterWeapon = nameof(BuyBetterWeapon);

    /// <summary>The shops looked over for something better to wear.</summary>
    public const string InspectShops = nameof(InspectShops);

    /// <summary>The ammunition their bow shoots bought and worn (stage 47).</summary>
    public const string Ammunition = nameof(Ammunition);

    /// <summary>A weapon with a curse's charges put on their weapon swap (stage 47: the Amazon's Wand of Lower Resistance).</summary>
    public const string WearOnSwap = nameof(WearOnSwap);

    /// <summary>Every reached town's shops looked over for a runeword's base.</summary>
    public const string HuntBases = nameof(HuntBases);

    /// <summary>The runewords their runes make put in the bases carried.</summary>
    public const string MakeRunewords = nameof(MakeRunewords);

    /// <summary>Crafted items made in the Horadric Cube, where the ingredients are there and the odds are worth them.</summary>
    public const string CraftItems = nameof(CraftItems);

    /// <summary>Rings, amulets and circlets gambled at the act's gambler, with gold to spare.</summary>
    public const string Gamble = nameof(Gamble);

    /// <summary>Potions bought.</summary>
    public const string BuyPotions = nameof(BuyPotions);

    /// <summary>Keys bought at the key vendor.</summary>
    public const string BuyKeys = nameof(BuyKeys);

    /// <summary>Items still unidentified (the tome was empty until the scrolls just bought) identified and sold.</summary>
    public const string IdentifyLeftovers = nameof(IdentifyLeftovers);

    /// <summary>Rejuvenation potions made in the cube.</summary>
    public const string CubeRejuvenations = nameof(CubeRejuvenations);

    /// <summary>The inventory packed for the most room.</summary>
    public const string PackInventory = nameof(PackInventory);

    /// <summary>A block of the inventory kept free for loot.</summary>
    public const string KeepReserve = nameof(KeepReserve);

    /// <summary>What the character wears remembered, for a corpse to be known by.</summary>
    public const string RememberGear = nameof(RememberGear);

    /// <summary>The gold left over put in the stash.</summary>
    public const string StashGold = nameof(StashGold);

    /// <summary>The quick visit's announcement in the log.</summary>
    public const string AnnounceQuickVisit = nameof(AnnounceQuickVisit);

    /// <summary>Something worn broken repaired (the quick visit's).</summary>
    public const string RepairBroken = nameof(RepairBroken);

    /// <summary>Something worn still broken replaced by another for the slot (the quick visit's).</summary>
    public const string ReplaceBroken = nameof(ReplaceBroken);

    /// <summary>Finds not identified yet identified when their gold is short, so that they can be sold (the quick visit's).</summary>
    public const string IdentifyWhenShort = nameof(IdentifyWhenShort);

    /// <summary>What the character has no use for sold when their gold is short of the mercenary or of a visit's potions (the quick visit's).</summary>
    public const string SellWhenShort = nameof(SellWhenShort);

    /// <summary>Potions bought when the belt runs short, and the belt refilled (the quick visit's).</summary>
    public const string TopUpPotions = nameof(TopUpPotions);
}

/// <summary>One step of a visit: the task it runs, the reason the panel shows while it runs, and what follows when it changed something.</summary>
/// <param name="Task">The task's name (see <see cref="TownTaskNames"/>).</param>
/// <param name="Because">The reason shown while it runs, or null for none.</param>
public sealed record TownStep(string Task, string? Because = null)
{
    /// <summary>
    /// What the character does meanwhile, as a player would say it, for the panel; null when nothing is seen of it (a line logged).
    /// The default is the task's own (<see cref="TownTaskWords.Doing"/>).
    /// </summary>
    public string? Doing { get; init; } = TownTaskWords.Doing(Task);

    /// <summary>The steps run (within this step's reason) when its task returns <c>TownTaskResult.Changed</c> (the routine's, Activities).</summary>
    public IReadOnlyList<TownStep> IfChanged { get; init; } = [];
}

/// <summary>Which steps a town visit runs, in order: <see cref="Full"/>, <see cref="Quick"/> and <see cref="Selling"/>.</summary>
public sealed class TownVisitProfile
{
    /// <summary>A visit named <paramref name="name"/> of <paramref name="steps"/>, in order.</summary>
    public TownVisitProfile(string name, IReadOnlyList<TownStep> steps)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(steps);
        (Name, Steps) = (name, steps);
    }

    /// <summary>The visit's name, as the log says it.</summary>
    public string Name { get; }

    /// <summary>The steps, in order.</summary>
    public IReadOnlyList<TownStep> Steps { get; }

    /// <summary>True when the visit happens only with them in their act's town (nothing is done elsewhere).</summary>
    public bool InTownOnly { get; init; } = true;

    /// <summary>The visit made instead when their corpse lies in town (null: this one regardless).</summary>
    public TownVisitProfile? WithCorpseInTown { get; init; }

    private const string Repairs = "worn items lose durability: repairs before gold goes elsewhere";

    private static readonly TownStep WearUpgradesStep = new(TownTaskNames.WearUpgrades);
    private static readonly TownStep GearMercenaryStep = new(TownTaskNames.GearMercenary);

    private static readonly TownStep HireWithSaleGoldStep = new(TownTaskNames.HireWithSaleGold, "a mercenary wanted at their side: brought back with the sale's gold")
    {
        IfChanged = [new(TownTaskNames.CloseDialog), new(TownTaskNames.TakeStashedUpgrades), GearMercenaryStep],
    };

    // What the shops sold is put on at the stash, and room made for it there: the cube's rejuvenations made first, while the potions bought for
    // them are still in the bag. (Parked in the stash for an armour, two of the three healing ones stayed there, and none was made with three
    // gems at hand; run3957 22:04:16-22:04:58, 23 December 2026.)
    private static readonly TownStep BeforeWearing = new(TownTaskNames.CubeRejuvenations);

    // What the character could not put on stays on the corpse while the bag has no room for it: fetched and worn as soon as the visit has made some.
    private static readonly TownStep CorpseOnceThereIsRoom = new(TownTaskNames.PickUpCorpse, "the rest of their gear on the corpse, now that the bag has room")
    {
        IfChanged = [new(TownTaskNames.CloseDialog), WearUpgradesStep],
    };

    /// <summary>
    /// Everything, in TownChores.Run's order: their corpse, the quest items, identify, the stash's upgrades, repairs, the
    /// upgrades worn, the mercenary geared, the cube's runes, the treasures stashed, the belt, the mercenary hired,
    /// keys merged, the loot sold, a better weapon and gear bought, the shops and every town's looked over, runewords made, potions and keys
    /// bought, the leftovers identified and sold, rejuvenations cubed, the inventory packed, and the gold stashed last
    /// (what selling brings in pays for the potions first).
    /// </summary>
    public static TownVisitProfile Full { get; } = new("full", [
        new(TownTaskNames.PickUpCorpse),
        new(TownTaskNames.LogCarried),
        new(TownTaskNames.RecoverQuestItems, "quest items left in the stash or cube, wanted carried"),
        new(TownTaskNames.LogMakeableRunewords),
        new(TownTaskNames.Identify, "unidentified items: to see whether they are worth keeping"),
        // (A Spirit was made and not worn: no room in their bag for the staff it took off.)
        new(TownTaskNames.StoreTreasures, "the bag cleared first: room for what the character changes out of"),
        new(TownTaskNames.TakeStashedUpgrades, "stashed items that beat what the character wears"),
        new(TownTaskNames.WearOldWeapon),
        new(TownTaskNames.Repair, Repairs),
        new(TownTaskNames.WearUpgrades, "carried items that beat what the character wears"),
        new(TownTaskNames.WearSetGroup) { IfChanged = [WearUpgradesStep] },
        new(TownTaskNames.GearMercenary, "items that beat what the mercenary wears"),
        new(TownTaskNames.CubeUpgrades, "runes a runeword lacks, made of the others; surplus low runes: three into the next in the cube"),
        new(TownTaskNames.StoreTreasures, "unique and set items of no use now: kept in the stash"),
        new(TownTaskNames.FreeBeltForHealing, "belt rows wanted for healing potions"),
        new(TownTaskNames.Repair, Repairs),
        new(TownTaskNames.HireMercenary, "a mercenary wanted at their side: hired again if they are gone"),
        // (Dead when the stash was looked through above, they had nothing taken out for them: a Studded Leather lay there while their
        // Rogue was brought back and died in a cap and nothing else, run3947 19:56:06-19:56:38, 23 December 2026.)
        new(TownTaskNames.TakeStashedUpgrades, "stashed items for the mercenary just brought back"),
        // (What came out for the character is put on too: where the act's resistances were still worked out at the first look through the stash, a helm with 30 of each came
        // out here, lay in the bag for two visits, and its lack was a death; run4688 15:27:31 and 15:28:54, 2 January 2027.)
        new(TownTaskNames.WearUpgrades, "carried items that beat what the character wears"),
        new(TownTaskNames.GearMercenary, "items that beat what the mercenary wears"),
        new(TownTaskNames.RefillBelt, "the belt refilled with potions"),
        new(TownTaskNames.MergeKeys, "key stacks put together before selling"),
        new(TownTaskNames.Sell, "loot of no use to them: sold for gold, room made"),
        CorpseOnceThereIsRoom,
        // (Before the potions: twice the damage saves more of them than their price buys. A wand sold for 1,917 went on potions, gloves and
        // keys, and the character went back to nine Skeleton Archers with their first Short Sword, run3941 19:06:29, 23 December 2026.)
        new(TownTaskNames.BuyBetterWeapon, "their attack swings the weapon: a better one, before the gold goes on potions")
        {
            IfChanged = [new(TownTaskNames.CloseDialog), WearUpgradesStep],
        },
        // (While the character stands there: what the character lacks is bought in the shop the character sold in, not on a second walk back to it after the
        // round of the others. What the rest of the visit uses up is bought after it.)
        // (And that shop left open for the look over the shops, which begins there: closed first, it was opened again for 3 s.)
        new(TownTaskNames.BuyPotions),
        HireWithSaleGoldStep,
        new(TownTaskNames.BuyMissingGear, "empty gear slots, their mercenary's hands too: filled from the smith's goods") { IfChanged = [new(TownTaskNames.CloseDialog), BeforeWearing, WearUpgradesStep, GearMercenaryStep] },
        // (Stage 47: a bow shoots from a quiver in the other hand.)
        new(TownTaskNames.Ammunition, "their bow's arrows: a spare quiver carried, a full one in their other hand"),
        new(TownTaskNames.InspectShops, "gold to spare: the shops looked over for something better to wear")
        {
            IfChanged = [new(TownTaskNames.CloseDialog), BeforeWearing, WearUpgradesStep, GearMercenaryStep],
        },
        new(TownTaskNames.CloseDialog),
        new(TownTaskNames.HuntBases, "a runeword whose runes the character has wants a base: every town's shops looked over")
        {
            IfChanged = [BeforeWearing, WearUpgradesStep, GearMercenaryStep],
        },
        // (Stage 47: the wand the look over the shops bought for their weapon swap.)
        new(TownTaskNames.WearOnSwap, "a wand whose curse breaks immunities: put on their weapon swap"),
        new(TownTaskNames.MakeRunewords) { IfChanged = [WearUpgradesStep, GearMercenaryStep] },
        // (After the runewords: their runes and gems go first.)
        new(TownTaskNames.CraftItems) { IfChanged = [WearUpgradesStep, GearMercenaryStep] },
        // (Their old staff, off for the runeword just made or the find of the shops, not carried until the next visit.)
        // (And a better find put where a worse one lay: that one sold in this visit, not carried to the next.)
        new(TownTaskNames.ClearBag, "what the character has just replaced, and all but charms and tools: kept in the stash")
        {
            IfChanged = [new(TownTaskNames.Sell), new(TownTaskNames.CloseDialog)],
        },
        new(TownTaskNames.BuyPotions),
        new(TownTaskNames.BuyKeys),
        // (Before the leftovers are identified: what the gambles gave is identified, and sold when of no use, in this visit.)
        new(TownTaskNames.Gamble, "over a million gold: rings, amulets and circlets gambled at the act's gambler") { IfChanged = [new(TownTaskNames.CloseDialog)] },
        new(TownTaskNames.IdentifyLeftovers),
        // (The last finds are sold only now: 20,612 gold for two of them five seconds after "of 39,996" was too little for the mercenary by 12,000, and to Travincal alone;
        // run4457 20:25:55-20:26:00, 29 December 2026.)
        HireWithSaleGoldStep,
        new(TownTaskNames.CubeRejuvenations),
        new(TownTaskNames.RefillBelt),
        new(TownTaskNames.MergeKeys),
        new(TownTaskNames.PackInventory),
        new(TownTaskNames.KeepReserve),
        CorpseOnceThereIsRoom,
        new(TownTaskNames.RememberGear),
        new(TownTaskNames.StashGold),
    ]);

    /// <summary>
    /// Back from a hit-and-run fight (healed already): something worn broken repaired (or replaced), the belt refilled,
    /// their mercenary brought back if they are dead, loot identified and sold when gold is short, potions bought only when it runs short (TownChores.Run with quick). With their corpse in town, the full visit.
    /// </summary>
    public static TownVisitProfile Quick { get; } = new("quick", [
        new(TownTaskNames.AnnounceQuickVisit),
        new(TownTaskNames.RepairBroken),
        new(TownTaskNames.ReplaceBroken),
        new(TownTaskNames.WearUpgrades, "carried items that beat what the character wears"),
        // (Their mercenary brought back when they are dead: before a boss the trip home is made for them (MercenaryService.
        // BringBackBeforeBoss), and a quick visit without them sent them back for them every 12 s, five tries of Andariel in a
        // minute, run3669 22:08:28-22:08:52, 19 December 2026. Nothing done while they live.)
        // (Before the potions, as in the full visit: the trip for them was weighed with the upkeep kept, the potions then took
        // 1,900 of it, and their resurrection waited for it again: off gold farming from the Chaos Sanctuary with three seals
        // open, run3775 11:12:35-11:12:47, 21 December 2026.)
        new(TownTaskNames.HireMercenary, "a mercenary wanted at their side: hired again if they are gone"),
        // (Alive again, they give back what the character does better with: brought back at the boss's door with an armour of 50 to every resistance on, they kept it through the
        // four tries after it, each ended by lightning; run4690 15:49:02-15:51:55, 2 January 2027.)
        new(TownTaskNames.GearMercenary, "items that beat what the mercenary wears"),
        new(TownTaskNames.RefillBelt),
        // (Before the potions, which their gold is for: back to the seal bosses with an empty belt and their mercenary dead, 1,598 gold
        // left and a Bone Wand of 8,749 in the bag; out of the game at 41 % life 30 s later, three opened seals lost with it, run3998
        // 12:32:52-12:33:25, 24 December 2026.)
        // (The finds identified first: only what is known is sold. Three magic finds of a gold hunt, a Clasped Orb, a Codex and a Ring, were carried through its town stops and
        // put in the stash unread, with 1,861 gold there of the 8,000 it was for; run4552 23:36:41-23:41:49, 30 December 2026.)
        new(TownTaskNames.IdentifyWhenShort),
        new(TownTaskNames.SellWhenShort),
        new(TownTaskNames.HireWithSaleGold, "a mercenary wanted at their side: brought back with the sale's gold"),
        new(TownTaskNames.TopUpPotions),
        // (Every try at a hard boss starts with a quick visit: run2778 made 12 and no whole one, and with 2.5 million the character
        // never gambled. What a gamble gave is identified, and sold when of no use, in the same visit.)
        new(TownTaskNames.Gamble, "over a million gold: rings, amulets and circlets gambled at the act's gambler")
        {
            IfChanged = [new(TownTaskNames.IdentifyLeftovers), new(TownTaskNames.CloseDialog)],
        },
        // (The potions bought for the cube's rejuvenations are in the inventory then: made, and into their column.)
        new(TownTaskNames.CubeRejuvenations),
        new(TownTaskNames.RefillBelt),
    ]) { WithCorpseInTown = Full };

    /// <summary>
    /// A selling trip (no room left for loot): identified, what is better worn, a dead mercenary brought back, the rest sold, potions bought when the belt runs short, keys merged, packed, the gold stashed; then back through
    /// the portal to the loot (TownChores.SellingVisit; made wherever the character is, as it was).
    /// </summary>
    public static TownVisitProfile Selling { get; } = new("selling", [
        new(TownTaskNames.Identify),
        // (What is better than what the character or the mercenary wears is put on now: left for the next whole visit, rare Sharkskin
        // Boots were carried through two selling trips, 2026-12-14, neither worn nor sold.)
        new(TownTaskNames.WearUpgrades, "carried items that beat what the character wears"),
        // (Dead, they are brought back here too: Ysmira's lay dead through a sale with 10,000 gold carried, and the character went back into the
        // Catacombs alone, driven out by four Ghouls 13 s later; run3981 08:08:33-08:09:25, 24 December 2026.)
        new(TownTaskNames.HireMercenary, "a mercenary wanted at their side: hired again if they are gone"),
        new(TownTaskNames.GearMercenary, "items that beat what the mercenary wears"),
        // (The treasures the character keeps make room in the stash, not at the vendor; what it has no room for is sold next.)
        new(TownTaskNames.StoreTreasures, "unique and set items of no use now: kept in the stash"),
        new(TownTaskNames.Sell),
        // (Potions when the belt runs short, in the shop the character sold in: sold at Jamella's with no mana potion left and
        // gone back without one, the character stood 30 s at the Hellforge for mana and was in town again for it 90 s later;
        // run3870 19:46:01-19:47:36, 22 December 2026.)
        new(TownTaskNames.TopUpPotions),
        new(TownTaskNames.HireWithSaleGold, "a mercenary wanted at their side: brought back with the sale's gold"),
        new(TownTaskNames.CloseDialog),
        // (The potions just bought for the cube's rejuvenation made into it: carried out again, the six filled the bag, and the long sword the
        // trip was made for had no room; run3991 10:36:26-10:36:29, 24 December 2026.)
        new(TownTaskNames.CubeRejuvenations),
        new(TownTaskNames.MergeKeys),
        new(TownTaskNames.PackInventory),
        new(TownTaskNames.StashGold),
    ]) { InTownOnly = false };
}
