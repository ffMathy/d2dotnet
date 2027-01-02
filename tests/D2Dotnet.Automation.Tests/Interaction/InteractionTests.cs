using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Interaction;

/// <summary>
/// Stage 33 of the architecture's migration: the objects, the NPCs, the cinematics, the pick-up and its policy, the chests and
/// shrines, and the town trips they start (Interaction.ObjectInteractor, NpcInteractor, Cinematics, LootCollector,
/// DefaultPickupPolicy, ShrineUser; Town.TownTripCheck; Items.InventoryRoom), over a game read from settable parts, a
/// clock whose waits move a fake time on and the seams recorded. Nothing walks: what is used stands beside them.
/// </summary>
public sealed partial class InteractionTests
{
    private static readonly Point Here = new(100, 100);

    // ---- The room (Items.InventoryRoom) ----

    [Fact]
    public void The_room_is_the_ten_by_four_grid_with_a_two_by_four_block_kept()
    {
        Assert.Equal(40, InventoryRoom.FreeCellsOf([]));
        Assert.True(InventoryRoom.HasReserve([]));
        var allButBlock = Fill(except: Block(8, 0, 2, 4));
        Assert.Equal(8, InventoryRoom.FreeCellsOf(allButBlock));
        Assert.True(InventoryRoom.HasReserve(allButBlock));
        Assert.True(InventoryRoom.Fits(allButBlock, 2, 2));
        Assert.False(InventoryRoom.FitsKeepingReserve(allButBlock, 2, 2));
        Assert.True(InventoryRoom.FitsKeepingReserve(Fill(except: [.. Block(8, 0, 2, 4), .. Block(0, 0, 1, 1)]), 1, 1));
        Assert.False(InventoryRoom.HasReserve(Fill(except: Block(0, 0, 1, 1))));
        Assert.Equal(12, InventoryRoom.LootRoom);
    }

    [Fact]
    public void In_a_fight_the_rejuvenations_in_the_bag_go_into_the_belt_once_its_own_are_drunk_and_go_first()
    {
        var healing = InBelt(ItemId.LightHealingPotion, ItemTypeCode.HealingPotion, 0);
        var spare = Carried(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 0, 0);
        Assert.True(BeltNeeds.RefillsFrom(new Belt { Items = [healing] }, [spare], PotionType.Rejuvenation));
        Assert.False(BeltNeeds.RefillsFrom(new Belt { Items = [healing, InBelt(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 3)] }, [spare], PotionType.Rejuvenation));
        Assert.False(BeltNeeds.RefillsFrom(new Belt { Items = [healing] }, [], PotionType.Rejuvenation));

        Item[] more = [.. Enumerable.Range(1, 3).Select(x => Carried(ItemId.LightHealingPotion, ItemTypeCode.HealingPotion, x, 0))];
        Item[] mana = [Carried(ItemId.LightManaPotion, ItemTypeCode.ManaPotion, 4, 0)];
        Assert.Equal([spare, more[0], mana[0]], D2Dotnet.Automation.Survival.BeltRefiller.InOrder([more, mana, [spare]], room: 6, most: 3));
    }

    [Fact]
    public void A_belt_column_holds_its_kind_rejuvenations_one_of_their_own()
    {
        Assert.True(InventoryRoom.FitsColumn(Potion(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion), PotionType.Healing));
        Assert.False(InventoryRoom.FitsColumn(Potion(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion), PotionType.Healing));
        Assert.True(InventoryRoom.FitsColumn(Potion(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion), PotionType.Rejuvenation));
        Assert.False(InventoryRoom.FitsColumn(Potion(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion), PotionType.Healing));
        Assert.False(InventoryRoom.FitsColumn(Potion(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion), PotionType.Mana));
    }

    // ---- The pick-up's policy (DefaultPickupPolicy, pure) ----

    [Fact]
    public void Gold_is_taken_while_worth_it_and_needs_no_room()
    {
        var rules = new Rules();
        var policy = rules.Policy();
        var gold = Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1);
        Assert.Equal(PickupVerdict.Take, policy.Decide(gold, Context(Fill())).Verdict);
        rules.Worth = (_, _, _, _, _, _) => false;
        Assert.Equal(PickupVerdict.Leave, policy.Decide(gold, Context(Fill())).Verdict);
    }

    [Fact]
    public void What_is_worth_it_is_asked_with_their_gold_carried_and_stashed_their_gear_and_their_mercenarys()
    {
        var rules = new Rules();
        int? gold = null;
        IReadOnlyList<Item>? worn = null, mercenaryWears = null;
        Monster? mercenary = null;
        rules.Worth = (_, _, equipped, total, merc, wears) =>
        {
            (gold, worn, mercenary, mercenaryWears) = (total, equipped, merc, wears);
            return false;
        };
        var helm = new Item { Id = new UnitId(50), Class = ItemId.Cap, Location = ItemLocation.Equipped };
        var mercenaryHelm = new Item { Id = new UnitId(51), Class = ItemId.Cap, Location = ItemLocation.Mercenary };
        var guard = new Monster { Id = new UnitId(9), Class = MonsterId.Guard };
        var inventory = new Inventory { Items = [helm, mercenaryHelm], Gold = 300, StashGold = [1000, 0, 0, 0] };
        Assert.Equal(PickupVerdict.Leave, rules.Policy().Decide(Ground(ItemId.Cap, "helm", 2, 2), new PickupContext(Character(), inventory, guard)).Verdict);
        Assert.Equal(1300, gold);
        Assert.Equal([helm], worn);
        Assert.Equal([mercenaryHelm], mercenaryWears);
        Assert.Same(guard, mercenary);
    }

    [Fact]
    public void With_gold_that_covers_what_the_character_wants_an_unidentified_magic_find_for_a_filled_slot_is_left()
    {
        var rules = new Rules();
        var armour = new Item { Id = new UnitId(50), Class = ItemId.Cap, Location = ItemLocation.Equipped };
        Item Find() => Ground(ItemId.Cap, "helm", 2, 2) with { Quality = ItemQuality.Magic };
        PickupContext Rich(int gold, params Item[] worn) => new(Character(), new Inventory { Items = [.. worn], Gold = gold, StashGold = [0, 0, 0, 0] }, null);
        Assert.Equal(PickupVerdict.Leave, rules.Policy().Decide(Find(), Rich(2_000_000, armour)).Verdict);
        // Under the goal, an empty slot, or a purchase wanting more: as before.
        Assert.Equal(PickupVerdict.Take, rules.Policy().Decide(Find(), Rich(50_000, armour)).Verdict);
        Assert.Equal(PickupVerdict.Take, rules.Policy().Decide(Find(), Rich(2_000_000)).Verdict);
        Assert.Equal(PickupVerdict.Take, new DefaultPickupPolicy(rules, rules, rules.Field) { GoldWanted = () => 3_000_000 }.Decide(Find(), Rich(2_000_000, armour)).Verdict);
    }

    [Fact]
    public void With_too_little_gold_for_a_visit_a_plain_piece_that_sells_for_a_potion_is_taken()
    {
        var rules = new Rules { Worth = (_, _, _, _, _, _) => false };
        var policy = new DefaultPickupPolicy(rules, rules, rules.Field) { VisitNeeds = () => 1_000 };
        Item Plain(int cost) => Ground(ItemId.Cap, "helm", 2, 2) is var item ? item with { Info = item.Info! with { Cost = cost } } : item;
        PickupContext With(int gold, params Item[] carried) => new(Character(), new Inventory { Items = [.. carried], Gold = gold, StashGold = [0, 0, 0, 0] }, null);
        Assert.Equal(PickupVerdict.Take, policy.Decide(Plain(205), With(39)).Verdict);
        // Worth less than a potion, the visit paid for, no room beside the block kept free, or nothing said of a visit: left.
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Plain(60), With(39)).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Plain(205), With(1_000)).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Plain(205), With(39, [.. Fill(except: Block(8, 0, 2, 4))])).Verdict);
        Assert.Equal(PickupVerdict.Leave, rules.Policy().Decide(Plain(205), With(39)).Verdict);
        // (A magic one sells for more: into the block too.)
        Assert.Equal(PickupVerdict.Take, policy.Decide(Plain(205) with { Quality = ItemQuality.Magic }, With(39, [.. Fill(except: Block(8, 0, 2, 4))])).Verdict);
    }

    [Fact]
    public void A_loose_scroll_is_left()
    {
        // (Stage 69, step 13: KeepPolicy.IsLooseScroll with a full tome, as the bot asked it: its tome carried with its 20.)
        var policy = new Rules().Policy();
        var scroll = Ground(ItemId.ScrollOfTownPortal, "tsc", 1, 1);
        var tome = Carried(ItemId.TomeOfTownPortal, "book", 0, 0) with { Stats = new StatList([new Stat(StatId.Quantity, 20)]) };
        Assert.Equal(PickupVerdict.Leave, policy.Decide(scroll, Context([tome])).Verdict);
        Assert.Equal(PickupVerdict.Take, policy.Decide(scroll, Context([tome with { Stats = new StatList([new Stat(StatId.Quantity, 19)]) }])).Verdict);
    }

    [Fact]
    public void An_item_that_fits_keeping_the_block_is_taken_and_one_that_needs_the_block_only_when_valuable()
    {
        var policy = new Rules().Policy();
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.Cap, "helm", 2, 2), Context([])).Verdict);
        var blockOnly = Fill(except: Block(8, 0, 2, 4));
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.Cap, "helm", 2, 2), Context(blockOnly)).Verdict);
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.Cap, "helm", 2, 2, ItemQuality.Magic), Context(blockOnly)).Verdict);
        // (A really big item, 2 by 3 or more, may take the block.)
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.QuiltedArmor, "tors", 2, 3), Context(blockOnly)).Verdict);
    }

    [Fact]
    public void A_small_item_takes_any_cell_once_the_block_is_gone()
    {
        var policy = new Rules().Policy();
        var oneCell = Fill(except: Block(0, 0, 1, 1));
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.SmallCharm, "scha", 1, 1), Context(oneCell)).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.Cap, "helm", 1, 3), Context(Fill(except: Block(0, 0, 1, 3)))).Verdict);
    }

    [Fact]
    public void A_valuable_item_with_no_room_needs_room_and_a_plain_one_is_left()
    {
        var policy = new Rules().Policy();
        Assert.Equal(PickupVerdict.NeedsRoom, policy.Decide(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare), Context(Fill())).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.Cap, "helm", 2, 2), Context(Fill())).Verdict);
    }

    [Fact]
    public void Gold_farming_takes_plain_gear_to_sell_while_it_fits_keeping_the_block()
    {
        var rules = new Rules { NoPotions = true };
        var policy = rules.Policy();
        var axe = Ground(ItemId.HandAxe, "axe", 1, 3);
        Assert.Equal(PickupVerdict.Take, policy.Decide(axe, Context([])).Verdict);
        rules.Wearable = false;
        // (Not wearable: the rest of the rules, and it fits keeping the block, so taken all the same.)
        Assert.Equal(PickupVerdict.Take, policy.Decide(axe, Context([])).Verdict);
    }

    [Fact]
    public void Healing_and_mana_potions_are_picked_up_for_the_belt_only()
    {
        var policy = new Rules().Policy();
        var healing = Ground(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 1, 1);
        // The belt has room and holds that potion: taken, also with the inventory full.
        var belt = new Belt { Equipped = ItemId.Sash, Items = [InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0)] };
        Assert.Equal(PickupVerdict.Take, policy.Decide(healing, Context(Fill(), belt)).Verdict);
        // No place in the belt: left, however empty the inventory.
        var full = new Belt { Items = [.. Enumerable.Range(0, 4).Select(c => InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, c))] };
        Assert.Equal(PickupVerdict.Leave, policy.Decide(healing, Context([], full)).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, 1, 1), Context([], full)).Verdict);
    }

    [Fact]
    public void A_potion_far_weaker_than_those_of_its_kind_the_character_carries_is_left()
    {
        // (run2946 00:42:55: a Healing Potion picked up in Hell sat above the Supers; the character died drinking it.)
        var policy = new Rules().Policy();
        var belt = new Belt { Equipped = ItemId.Sash, Items = [InBelt(ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion, 0), InBelt(ItemId.SuperManaPotion, ItemTypeCode.ManaPotion, 2)] };
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.HealingPotion, ItemTypeCode.HealingPotion, 1, 1), Context([], belt)).Verdict);
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.ManaPotion, ItemTypeCode.ManaPotion, 1, 1), Context([], belt)).Verdict);
        // A Greater one gives more than half a Super's: taken; and any healing one while the character carries none stronger.
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 1, 1), Context([], belt)).Verdict);
        var weak = new Belt { Equipped = ItemId.Sash, Items = [InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0)] };
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.HealingPotion, ItemTypeCode.HealingPotion, 1, 1), Context([], weak)).Verdict);
    }

    [Fact]
    public void A_rejuvenation_waits_in_the_inventory_for_a_place_in_the_belt_up_to_three()
    {
        var policy = new Rules().Policy();
        var rejuvenation = Ground(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 1, 1);
        var full = new Belt { Items = [.. Enumerable.Range(0, 4).Select(c => InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, c))] };
        Assert.Equal(PickupVerdict.Take, policy.Decide(rejuvenation, Context([], full)).Verdict);
        var three = Enumerable.Range(0, DefaultPickupPolicy.RejuvenationsWaiting).Select(i => Carried(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, i, 0)).ToList();
        Assert.Equal(PickupVerdict.Leave, policy.Decide(rejuvenation, Context(three, full)).Verdict);
    }

    [Fact]
    public void A_potion_that_would_take_a_column_beyond_its_kinds_in_the_layout_is_left()
    {
        var policy = new Rules { Layout = [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Wearable = false }.Policy();
        // Three columns of healing, full (no belt worn: one row), the fourth empty.
        var belt = new Belt { Items = [.. Enumerable.Range(0, 3).Select(c => InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, c))] };
        Assert.Equal(PickupVerdict.Leave, policy.Decide(Ground(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 1, 1), Context([], belt)).Verdict);
        Assert.Equal(PickupVerdict.Take, policy.Decide(Ground(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, 1, 1), Context([], belt)).Verdict);
    }

    // ---- The town trips (TownTripCheck) ----

    // (Ysmira out of the Pit for a Bardiche, a pack round the portal, twice: run3983 08:43:03 and 08:45:03, 24 December 2026.)
    [Fact]
    public async Task No_trip_to_sell_while_a_dangerous_pack_stands_round_them()
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare);
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        var beset = true;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Beset = () => beset,
        };
        Assert.False(await trips.NoRoomForAsync(ring));
        Assert.False(await trips.NoRoomForAsync(ring));
        Assert.Empty(f.Portals.Calls);
        Assert.Single(f.TripLines.Lines);
        // (The pack dead: at once, no five minutes counted from the trip not made.)
        beset = false;
        Assert.True(await trips.NoRoomForAsync(ring));
    }

    // (Out of the way back to Lister's pack for a magic helm: run4413 09:02:26, 29 December 2026.)
    [Fact]
    public async Task No_trip_to_sell_while_a_boss_waits_but_for_a_unique()
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            BossWaits = () => true,
        };
        Assert.False(await trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Empty(f.Portals.Calls);
        Assert.Equal("No room for the Rare Ring: left lying for now, the boss under way comes first.", Assert.Single(f.TripLines.Lines));
        Assert.True(await trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Unique)));
    }

    [Fact]
    public async Task A_valuable_find_with_no_room_goes_to_town_to_sell_and_back_once_in_five_minutes()
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare);
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.True(await f.Trips.NoRoomForAsync(ring));
        Assert.Equal(["home: No room for the Rare Ring: to sell", "back towards BloodMoor"], f.Portals.Calls);
        Assert.Equal(["selling visit"], f.Rules.Calls);
        Assert.Contains("No room for the Rare Ring: to town to sell, and back by the portal.", f.TripLines.Lines);
        Assert.Contains("Back in BloodMoor after selling: picking up on.", f.TripLines.Lines);
        // Within five minutes: no trip, the find is left.
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.False(await f.Trips.NoRoomForAsync(ring));
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(5.1));
        Assert.True(await f.Trips.NoRoomForAsync(ring));
    }

    [Fact]
    public async Task A_small_find_takes_a_potion_s_place_instead_of_a_trip()
    {
        var f = new Fixture();
        f.Portals.Back = true;
        List<Item> bag = [.. Fill([(9, 3)]), Carried(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 9, 3)];
        f.Scene.Inventory = new Inventory { Items = bag };
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Of(command =>
        {
            Assert.True(Assert.IsType<MakeRoom>(command).SparePotionsOnly);
            f.Scene.Inventory = new Inventory { Items = [.. bag.Where(i => !i.IsHealingPotion)] };
        }), f.Clock, f.TripLines);
        Assert.True(await trips.NoRoomForAsync(Ground(ItemId.SolRune, "rune", 1, 1)));
        Assert.Empty(f.Portals.Calls);
    }

    // (A Voulge for the mercenary's Insight, left beside fifteen potions; run4183 18:10:32, 26 December 2026.)
    [Theory]
    [InlineData(ItemQuality.Unique, true)]
    [InlineData(ItemQuality.Rare, false)]
    public async Task A_large_find_that_does_not_come_again_takes_the_place_of_potions_too(ItemQuality quality, bool room)
    {
        var f = new Fixture();
        // Eight potions strewn over the bag, no two of them beside one another, and the rest full.
        (int X, int Y)[] at = [(0, 0), (2, 1), (4, 0), (6, 1), (8, 2), (1, 3), (3, 3), (9, 3)];
        List<Item> bag = [.. Fill(at), .. at.Select(p => Carried(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, p.X, p.Y))];
        f.Scene.Inventory = new Inventory { Items = bag };
        var asked = 0;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Of(command =>
        {
            if (command is not MakeRoom { SparePotionsOnly: true })
                return;
            asked++;
            f.Scene.Inventory = new Inventory();
        }), f.Clock, f.TripLines);
        try
        {
            Assert.Equal(room, await trips.NoRoomForAsync(Ground(ItemId.Voulge, "pole", 2, 4, quality)));
        }
        catch (NeedTownException) when (!room)
        {
        }

        Assert.Equal(room ? 1 : 0, asked);
    }

    [Fact]
    public async Task Out_of_a_boss_s_level_only_a_unique_or_set_item_is_worth_a_selling_trip()
    {
        var f = new Fixture();
        f.BossLevels.Add(AreaId.BloodMoor);
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Empty(f.Portals.Calls);
        Assert.True(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Unique)));
    }

    // (The Tal Rune the Countess was killed for, left lying a few seconds after a trip to sell; run4552 23:52:33, 30 December 2026.)
    [Theory]
    [InlineData(ItemId.TalRune, true)]
    [InlineData(ItemId.ShaelRune, false)]
    public async Task The_rune_the_runs_are_made_for_is_worth_a_trip_whenever_the_last_one_was(ItemId rune, bool goes)
    {
        var f = new Fixture();
        f.BossLevels.Add(AreaId.BloodMoor);
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Hunted = r => r == ItemId.TalRune,
        };
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.True(await trips.NoRoomForAsync(Ground(ItemId.FalRune, "r19", 1, 1, ItemQuality.Normal)));
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.Equal(goes, await trips.NoRoomForAsync(Ground(rune, "rune", 1, 1, ItemQuality.Normal)));
    }

    // (An Ort Rune left lying with a bag full of charms; a Fal Rune is never: the user, 27 December 2026.)
    [Fact]
    public async Task A_rare_rune_is_worth_a_trip_out_of_any_level_at_any_time_once()
    {
        var f = new Fixture();
        f.BossLevels.Add(AreaId.BloodMoor);
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Back = true;
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.KoRune, "rune", 1, 1)));
        Assert.Empty(f.Portals.Calls);
        // (No room made at the first: not to town again and again for the one.)
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.FalRune, "rune", 1, 1)));
        var calls = f.Portals.Calls.Count;
        Assert.True(calls > 0);
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.FalRune, "rune", 1, 1)));
        Assert.Equal(calls, f.Portals.Calls.Count);
        // Another, a moment later.
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.True(await f.Trips.NoRoomForAsync(Ground(ItemId.LemRune, "rune", 1, 1)));
    }

    [Fact]
    public async Task No_selling_trip_with_nothing_that_sells()
    {
        var f = new Fixture();
        f.Portals.Back = true;
        await using var host = TestHost.Over(new FakeGame(), _ => { });
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = host.GetRequiredService<SellPolicy>(),
        };
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare);
        // (Chipped gems: supplies, kept.)
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.False(await trips.NoRoomForAsync(ring));
        Assert.False(await trips.NoRoomForAsync(ring));
        Assert.Empty(f.Portals.Calls);
        Assert.Single(f.TripLines.Lines, l => l.Contains("no trip to sell", StringComparison.Ordinal));
        // Nor for a unique, with nothing to sell or to stash; with a treasure in the pack, the stash makes the room.
        var unique = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Unique);
        Assert.False(await trips.NoRoomForAsync(unique));
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Skip(1), new Item { Id = new UnitId(900), Class = ItemId.Amulet, Quality = ItemQuality.Set, IsIdentified = true, Location = ItemLocation.Inventory }] };
        Assert.False(await trips.NoRoomForAsync(ring));
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.True(await trips.NoRoomForAsync(unique));
    }

    // (Four rare helms, shields and swords left in five minutes of farming gold, the bag's last cells holding gems and a rune; run4245 10:48:59-10:51:27, 27 December 2026.)
    [GoldenTheory]
    [InlineData(true, ItemQuality.Rare, true)]
    [InlineData(false, ItemQuality.Rare, false)]
    [InlineData(true, ItemQuality.Magic, false)]
    public async Task After_gold_a_rare_find_pays_for_the_trip_itself(bool hunting, ItemQuality quality, bool goes)
    {
        var f = new Fixture();
        f.Rules.NoPotions = hunting;
        f.Portals.Back = true;
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        var data = GoldenGame.Install!.Data;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = new SellPolicy(data, new GearEvaluator(data, _ => null)),
        };
        Assert.Equal(goes, await trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, quality)));
    }

    // (A magic Templar Coat left beside the Countess half a minute after a trip, 30,000 gold held: run4392 00:39:11, 29 December 2026.)
    [GoldenTheory]
    [InlineData(Difficulty.Hell, 30_000, true)]
    [InlineData(Difficulty.Hell, 200_000, false)]
    [InlineData(Difficulty.Nightmare, 30_000, false)]
    [InlineData(Difficulty.Hell, 30_000, true, ItemId.MeshBoots)]
    [InlineData(Difficulty.Hell, 30_000, false, ItemId.HeavyBoots)] // sold for 571 gold: run4415 09:50:06, 29 December 2026
    public async Task In_Hell_short_of_gold_a_magic_find_pays_for_a_trip_whenever_the_last_one_was(Difficulty difficulty, int gold, bool goes, ItemId kind = ItemId.Ring)
    {
        var f = new Fixture();
        f.Navigation.Act = new() { Levels = f.Navigation.Act.Levels, Difficulty = difficulty };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory { Gold = gold };
        var data = GoldenGame.Install!.Data;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = new SellPolicy(data, new GearEvaluator(data, _ => null)),
        };
        // A trip for a rare rune first: the five minutes run.
        f.Scene.Inventory = new Inventory { Items = Fill(), Gold = gold };
        Assert.True(await trips.NoRoomForAsync(Ground(ItemId.FalRune, "r19", 1, 1, ItemQuality.Normal)));
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Select(i => i with { Id = new UnitId(i.Id.Value + 5000) })], Gold = gold };
        Assert.Equal(goes, await trips.NoRoomForAsync(Ground(kind, "ring", 1, 1, ItemQuality.Magic) with { Id = new UnitId(8000), Info = data.Items.Find(kind) }));
    }

    // (39 cells of potions, charms, tomes and the cube, and a ring to sell, 23 s to town and back for a Double Axe there was no room for
    // after it either; run4018 18:59:53, 24 December 2026.)
    [Fact]
    public async Task No_selling_trip_when_what_stays_in_the_bag_leaves_no_room_for_the_find()
    {
        var f = new Fixture();
        f.Portals.Back = true;
        await using var host = TestHost.Over(new FakeGame(), _ => { });
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = host.GetRequiredService<SellPolicy>(),
        };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Item amulet = new() { Id = new UnitId(902), Class = ItemId.Amulet, Quality = ItemQuality.Set, IsIdentified = true, Location = ItemLocation.Inventory };
        IEnumerable<Item> Keys(int count) => Fill().Take(count).Select(i => Carried(ItemId.Key, "key", i.Position.X, i.Position.Y));
        var axe = Ground(ItemId.DoubleAxe, "axe", 2, 3, ItemQuality.Unique);
        f.Scene.Inventory = new Inventory { Items = [.. Keys(39), amulet] };
        Assert.False(await trips.NoRoomForAsync(axe));
        Assert.False(await trips.NoRoomForAsync(axe));
        Assert.Empty(f.Portals.Calls);
        Assert.Single(f.TripLines.Lines, l => l.Contains("nor would there be after a sale", StringComparison.Ordinal));
        // The cell of the amulet, stashed, does for a find of one.
        Assert.True(await trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Unique)));
    }

    // (A Bill with four sockets for the mercenary's Insight was left lying for a bag full of charms, which the trip itself parks; run4313 05:40:55, 28 December 2026.)
    [GoldenTheory]
    [InlineData(ItemQuality.Unique, true, true)]
    [InlineData(ItemQuality.Unique, false, false)]
    [InlineData(ItemQuality.Magic, true, false)]
    public async Task Charms_that_can_wait_in_the_stash_do_not_keep_a_find_that_comes_once_lying(ItemQuality quality, bool roomInTheStash, bool goes)
    {
        var f = new Fixture();
        f.Portals.Back = true;
        var data = GoldenGame.Install!.Data;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = new SellPolicy(data, new GearEvaluator(data, _ => null)) { Keeps = i => i.Class == ItemId.SmallCharm },
            CanPark = _ => roomInTheStash,
        };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Item amulet = new() { Id = new UnitId(902), Class = ItemId.Amulet, Quality = ItemQuality.Set, IsIdentified = true, Location = ItemLocation.Inventory };
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Take(39).Select(i => Carried(ItemId.SmallCharm, "scha", i.Position.X, i.Position.Y) with { Quality = ItemQuality.Magic, IsIdentified = true }), amulet] };
        Assert.Equal(goes, await trips.NoRoomForAsync(Ground(ItemId.DoubleAxe, "axe", 2, 3, quality)));
    }

    // (A Field Plate with two sockets for the mercenary's Smoke left lying two minutes after a trip for a magic helm: run4342 12:22:30, 28 December 2026.)
    [Theory]
    [InlineData(ItemQuality.Set, true, true)]
    [InlineData(ItemQuality.Unique, true, true)]
    [InlineData(ItemQuality.Unique, false, false)]
    [InlineData(ItemQuality.Rare, true, false)]
    public async Task A_find_they_are_after_that_does_not_come_again_waits_for_no_five_minutes(ItemQuality quality, bool wished, bool goes)
    {
        var f = new Fixture();
        f.Portals.Back = true;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Wishes = new WishesFor(i => wished && i.Class == ItemId.Amulet),
        };
        f.Scene.Inventory = new Inventory { Items = Fill() };
        await trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare));
        var calls = f.Portals.Calls.Count;
        Assert.True(calls > 0);
        var find = Ground(ItemId.Amulet, "amul", 1, 1, quality);
        await trips.NoRoomForAsync(find);
        Assert.Equal(goes, f.Portals.Calls.Count > calls);
        Assert.Equal(!goes, f.TripLines.Lines.Any(l => l.Contains("Amulet: left lying for now", StringComparison.Ordinal)));
        // (Once for each.)
        calls = f.Portals.Calls.Count;
        await trips.NoRoomForAsync(find);
        Assert.Equal(calls, f.Portals.Calls.Count);
    }

    // (A Broad Sword for their Spirit passed three times in the River of Flame: run4497 06:36:02, 30 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_base_they_are_after_is_fetched_out_of_a_boss_level_too(bool wished)
    {
        var f = new Fixture();
        f.Portals.Back = true;
        var data = GoldenGame.Install!.Data;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            BossLevels = new HashSet<AreaId> { f.Movement.Area },
            Selling = new SellPolicy(data, new GearEvaluator(data, _ => null) { IsRunewordBase = i => i.Class == ItemId.BroadSword }) { Keeps = i => i.Class == ItemId.SmallCharm },
            Wishes = new WishesFor(i => wished && i.Class == ItemId.BroadSword),
            CanPark = _ => true,
        };
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Select(i => Carried(ItemId.SmallCharm, "scha", i.Position.X, i.Position.Y) with { Quality = ItemQuality.Magic, IsIdentified = true })] };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        var find = Ground(ItemId.BroadSword, "swor", 2, 3, ItemQuality.Normal);
        Assert.True(trips.Selling.IsBase(find));
        Assert.Equal(wished, await trips.NoRoomForAsync(find));
        Assert.Equal(wished, f.Portals.Calls.Count > 0);
        Assert.Equal(!wished, f.TripLines.Lines.Contains("No room for the Normal BroadSword: left lying, no trip to sell is made out of this level."));
    }

    private sealed class WishesFor(Func<Item, bool> wanted) : IWishList
    {
        public Wish? For(Item item) => wanted(item) ? new Wish(WishKind.Supply, "looked for") : null;

        public IReadOnlyDictionary<UnitId, Wish> Reasons => new Dictionary<UnitId, Wish>();

        public IReadOnlyList<OpenWish> Open => [];

        public int Needed(ItemId rune) => 0;

        public void Refresh()
        {
        }
    }

    [Fact]
    public async Task In_town_before_a_round_the_bag_is_emptied_when_room_runs_short_once_and_only_of_what_sells()
    {
        var f = new Fixture();
        await using var host = TestHost.Over(new FakeGame(), _ => { });
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            Selling = host.GetRequiredService<SellPolicy>(),
        };
        var visits = 0;
        f.Rules.OnSellingVisit = () => visits++;
        Item found = new() { Id = new UnitId(901), Class = ItemId.Cap, Quality = ItemQuality.Magic, Location = ItemLocation.Inventory };
        f.Scene.Inventory = new Inventory { Items = [.. Fill(except: Block(8, 0, 2, 4)), found] };
        await trips.EmptyTheBagAsync(); // in the field
        f.Movement.Area = AreaId.RogueEncampment;
        f.Scene.Inventory = new Inventory { Items = [.. Fill(except: Block(6, 0, 4, 4)), found] };
        await trips.EmptyTheBagAsync(); // room enough for the round
        Assert.Equal(0, visits);
        f.Scene.Inventory = new Inventory { Items = [.. Fill(except: Block(8, 0, 2, 4)), found] };
        await trips.EmptyTheBagAsync();
        await trips.EmptyTheBagAsync(); // kept after the sale: not for sale
        Assert.Equal(1, visits);
        trips.ForgetGame();
        f.Scene.Inventory = new Inventory { Items = Fill() };
        await trips.EmptyTheBagAsync(); // supplies alone
        Assert.Equal(1, visits);
        Assert.Empty(f.Portals.Calls);
    }

    [Fact]
    public void A_selling_trip_puts_the_treasures_in_the_stash_before_the_sale()
    {
        var steps = TownVisitProfile.Selling.Steps.Select(s => s.Task).ToList();
        Assert.InRange(steps.IndexOf(TownTaskNames.StoreTreasures), steps.IndexOf(TownTaskNames.Identify), steps.IndexOf(TownTaskNames.Sell));
    }

    [Theory]
    [InlineData(ItemId.AntidotePotion, ItemTypeCode.AntidotePotion)]
    [InlineData(ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion)]
    [InlineData(ItemId.ThawingPotion, ItemTypeCode.ThawingPotion)]
    [InlineData(ItemId.ScrollOfTownPortal, "scro")]
    public async Task No_selling_trip_for_a_supply(ItemId supply, string type)
    {
        var f = new Fixture();
        f.Portals.Back = true;
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.False(await f.Trips.NoRoomForAsync(Ground(supply, type, 1, 1, ItemQuality.Normal)));
        Assert.Empty(f.Portals.Calls);
        // (The same pack, for a find: the trip is made.)
        Assert.True(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
    }

    [Fact]
    public async Task No_selling_trip_on_a_retreat_or_without_a_scroll()
    {
        var f = new Fixture();
        f.Navigation.Retreating = true;
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        f.Navigation.Retreating = false;
        f.Portals.Scrolls = 0;
        Assert.False(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Empty(f.Portals.Calls);
    }

    [Fact]
    public async Task A_selling_trip_that_cannot_go_or_come_back_is_a_town_errand()
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Portals.Home = false;
        var e = await Assert.ThrowsAsync<NeedTownException>(async () => await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Equal("No room for the Rare Ring: to town to sell.", e.Message);
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(6));
        f.Portals.Home = true;
        f.Portals.Back = false;
        e = await Assert.ThrowsAsync<NeedTownException>(async () => await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Equal("No room for the Rare Ring: sold, but the portal back to BloodMoor did not take them.", e.Message);
    }

    [Fact]
    public async Task Gold_farming_sells_whenever_the_room_runs_out()
    {
        var f = new Fixture();
        f.Rules.NoPotions = true;
        f.Portals.Back = true;
        f.Scene.Inventory = new Inventory { Items = Fill() };
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory();
        Assert.True(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        // (At once again: no five minutes between the trips while gold farming.)
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.True(await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare)));
        Assert.Equal(4, f.Portals.Calls.Count);
    }

    [Fact]
    public async Task Gold_farming_makes_no_second_trip_with_only_what_the_first_could_not_sell()
    {
        var f = new Fixture();
        f.Rules.NoPotions = true;
        f.Portals.Back = true;
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare);
        f.Scene.Inventory = new Inventory { Items = Fill() };
        Assert.False(await f.Trips.NoRoomForAsync(ring)); // (there and back, nothing sold)
        Assert.Equal(2, f.Portals.Calls.Count);
        Assert.False(await f.Trips.NoRoomForAsync(ring));
        Assert.Equal(2, f.Portals.Calls.Count);
        // A potion picked up since: nothing to sell, no trip for it. (Run4404 05:07:06, 29 December 2026.)
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Skip(1), Carried(ItemId.FullRejuvenationPotion, ItemTypeCode.RejuvPotion, 0, 0) with { Id = new UnitId(4001) }] };
        Assert.False(await f.Trips.NoRoomForAsync(ring));
        Assert.Equal(2, f.Portals.Calls.Count);
        // Something new picked up since: it may sell.
        f.Scene.Inventory = new Inventory { Items = [.. Fill().Skip(1), Carried(ItemId.ChippedRuby, "gem", 0, 0) with { Id = new UnitId(4000) }] };
        Assert.False(await f.Trips.NoRoomForAsync(ring));
        Assert.Equal(4, f.Portals.Calls.Count);
    }

    // (A bow for the mercenary's Insight left by the Countess after a trip to town for it, the bag full of charms: run4075 08:51:42, 25 December 2026.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_only_kept_items_left_after_the_sale_they_are_parked_for_the_find(bool parks)
    {
        var f = new Fixture();
        f.Portals.Back = true;
        f.Rules.Parks = parks;
        f.Scene.Inventory = new Inventory { Items = Fill() };
        await f.Trips.NoRoomForAsync(Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare));
        Assert.Contains("park for Ring", f.Rules.Calls);
        Assert.Equal(!parks, f.TripLines.Lines.Any(l => l.Contains("Still no room", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task In_town_there_is_no_selling_trip_to_make()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        Assert.False(await f.Trips.SellingTripAsync("Full"));
        Assert.Empty(f.Portals.Calls);
    }

    [Fact]
    public void Gear_nearly_broken_sends_them_for_repairs_with_the_gold_once_in_ten_minutes()
    {
        var f = new Fixture();
        f.Trips.RepairTripIfDue();
        var worn = new Item { Id = new UnitId(60), Class = ItemId.Cap, Location = ItemLocation.Equipped, Stats = new StatList([new Stat(StatId.Durability, 1), new Stat(StatId.MaxDurability, 20)]) };
        f.Scene.Inventory = new Inventory { Items = [worn], Gold = 100 };
        f.Trips.RepairTripIfDue(); // (not the 200 gold a repair needs)
        f.Scene.Inventory = new Inventory { Items = [worn], Gold = 500 };
        var e = Assert.Throws<NeedTownException>(f.Trips.RepairTripIfDue);
        Assert.StartsWith("Equipment is nearly broken (5", e.Message, StringComparison.Ordinal);
        Assert.EndsWith("durability left): to town for repairs.", e.Message, StringComparison.Ordinal);
        f.Trips.RepairTripIfDue();
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(11));
        f.Rules.Affordable = false;
        f.Trips.RepairTripIfDue();
    }

    // (The High Council's Amplify Damage carried into the Durance of Hate, and six Maulers there; run4363 17:24:42-17:25:21, 28 December 2026.)
    [Fact]
    public async Task A_curse_that_doubles_the_blows_is_lifted_in_town_when_the_portal_is_beside_them_once_a_minute()
    {
        var f = new Fixture();
        f.Portals.Back = f.Rules.PotionsOnly = true;
        var beside = false;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            PortalBeside = () => beside,
        };
        f.Movement.States = [StateId.AmplifyDamage];
        Assert.False(trips.WantsCurseTrip());
        beside = true;
        f.Movement.States = [StateId.Weaken];
        Assert.False(trips.WantsCurseTrip());
        f.Movement.States = [StateId.AmplifyDamage];
        Assert.True(await trips.CurseTripAsync());
        Assert.False(trips.WantsCurseTrip()); // (not again at once)
        f.Clock.Fake.Advance(TownTripCheck.CurseTripEvery);
        Assert.True(trips.WantsCurseTrip());
    }

    // (On into the Spider Cavern with three, and no way out stood there; run4572 06:21:52, 31 December 2026.)
    [Fact]
    public async Task With_the_scrolls_for_a_flight_alone_left_where_the_portal_comes_along_they_go_to_town_for_more()
    {
        var f = new Fixture();
        f.Portals.Back = f.Rules.PotionsOnly = true;
        var along = true;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            PortalComesAlong = _ => along,
        };
        f.Scene.Inventory = new() { Items = [], Gold = 5_000 };
        f.Portals.Scrolls = 4;
        Assert.False(trips.WantsScrollsTrip());
        f.Portals.Scrolls = 3;
        Assert.True(trips.WantsScrollsTrip());
        along = false;
        Assert.False(trips.WantsScrollsTrip());
        along = true;
        f.Scene.Inventory = new() { Items = [], Gold = 100 };
        Assert.False(trips.WantsScrollsTrip());
        f.Scene.Inventory = new() { Items = [], Gold = 5_000 };
        Assert.True(await trips.ScrollsTripAsync());
        Assert.False(trips.WantsScrollsTrip()); // (it brought none: not again at once)
        f.Clock.Fake.Advance(TownTripCheck.ScrollsTripEvery);
        Assert.True(trips.WantsScrollsTrip());
        // (One that filled the tome bars none.)
        f.Rules.OnSellingVisit = () => f.Portals.Scrolls = 20;
        Assert.True(await trips.ScrollsTripAsync());
        f.Portals.Scrolls = 3;
        Assert.True(trips.WantsScrollsTrip());
    }

    // (Ten javelins in hand and bag, and none left in the first fight of the Catacombs; run4175 14:23:07-14:24:09, 26 December 2026.)
    [Fact]
    public async Task Fewer_throws_than_a_fight_takes_send_them_to_the_smith_and_none_left_at_once_but_once()
    {
        var f = new Fixture();
        f.Portals.Back = f.Rules.PotionsOnly = true;
        int? throws = TownTripCheck.ThrowsForAFight;
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            ThrowsCarried = () => throws,
            OutOfThrows = () => throws == 0,
        };
        Assert.False(trips.WantsThrowsTrip());
        throws = null; // (an attack that is not thrown)
        Assert.False(trips.WantsThrowsTrip());
        throws = 10;
        Assert.True(await trips.ThrowsTripAsync());
        Assert.False(trips.WantsThrowsTrip()); // (not again at once)
        f.Clock.Fake.Advance(TownTripCheck.ThrowsTripEvery);
        Assert.True(trips.WantsThrowsTrip());
        // The last one thrown: home at once, and not again until there were some.
        throws = 0;
        var player = f.Movement.Heart.Player();
        Assert.Throws<NeedTownException>(() => trips.RepairWhenBroken(player));
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(5));
        trips.RepairWhenBroken(player);
        throws = 40;
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(5));
        trips.RepairWhenBroken(player);
        throws = 0;
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(5));
        Assert.Throws<NeedTownException>(() => trips.RepairWhenBroken(player));
    }

    // (On through the Durance of Hate with a potion or two and 228,000 gold: run4132 01:45:03, 26 December 2026.)
    [Fact]
    public async Task Hardly_any_healing_potion_left_sends_them_to_town_and_back_with_the_gold_for_more()
    {
        var f = new Fixture();
        f.Portals.Back = f.Rules.PotionsOnly = true;
        var leavingLoses = false;
        var hammerdin = D2Dotnet.Automation.Characters.Profiles.Hammerdin;
        var profile = hammerdin with { Belt = hammerdin.Belt with { HealingColumns = 4 } };
        var trips = new TownTripCheck(f.Movement.Heart, f.Navigation, f.Navigation, f.Rules.Field, new Lazy<IRepairBudget>(f.Rules), f.Scene.Reader, f.Portals, RecordingBus.Over(f.Portals, f.Rules), f.Clock, f.TripLines)
        {
            FightLostByLeaving = () => leavingLoses,
            Profile = () => profile,
        };
        Item belt = new() { Id = new UnitId(70), Class = ItemId.Belt, Location = ItemLocation.Equipped };
        Inventory With(int potions, int gold) => new()
        {
            Items = [belt, .. Enumerable.Range(0, potions).Select(i => Carried(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, i, 0))],
            Gold = gold,
        };
        var least = 4 * With(0, 0).Belt.Rows / 2;
        f.Scene.Inventory = With(least, 5_000);
        Assert.False(trips.WantsPotionTrip());
        f.Scene.Inventory = With(least - 1, 100);
        Assert.False(trips.WantsPotionTrip());
        // (With one left or none the monsters may be nearer.)
        f.Scene.Inventory = With(1, 5_000);
        Assert.Equal(TownErrandInterjection.QuietWithin / 2, trips.QuietForPotions());
        Assert.True(trips.OutOfPotions());
        f.Scene.Inventory = With(0, 5_000);
        Assert.True(trips.OutOfPotions());
        // (Not from a fight that begins anew when it is left: run4274 19:59:23, 27 December 2026.)
        leavingLoses = true;
        Assert.False(trips.OutOfPotions());
        Assert.False(await trips.PotionTripAsync());
        leavingLoses = false;
        f.Scene.Inventory = With(2, 5_000);
        Assert.Equal(TownErrandInterjection.QuietWithin, trips.QuietForPotions());
        f.Scene.Inventory = With(least - 1, 5_000);
        Assert.True(trips.WantsPotionTrip());
        Assert.True(await trips.PotionTripAsync());
        Assert.Equal(1, f.Rules.Healed);
        Assert.Contains(f.TripLines.Lines, l => l.Contains("with their potions", StringComparison.Ordinal));
        Assert.False(trips.WantsPotionTrip()); // (not again at once)
        f.Clock.Fake.Advance(TownTripCheck.PotionTripEvery);
        Assert.True(trips.WantsPotionTrip());
        // (One that filled the belt bars none: run4289 00:55:37, 28 December 2026.)
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = With(least, 5_000);
        Assert.True(await trips.PotionTripAsync());
        Assert.False(trips.WantsPotionTrip());
        f.Scene.Inventory = With(0, 5_000);
        Assert.True(trips.OutOfPotions());
    }

    [Fact]
    public void Something_broken_sends_them_to_the_smith_once_per_item()
    {
        var f = new Fixture();
        var broken = new Item { Id = new UnitId(61), Class = ItemId.Cap, Location = ItemLocation.Equipped, IsBroken = true };
        f.Scene.Inventory = new Inventory { Items = [broken] };
        var e = Assert.Throws<NeedTownException>(() => f.Trips.RepairWhenBroken(f.Movement.Player()));
        Assert.Equal("Their Cap is broken: to town to repair it.", e.Message);
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(3));
        f.Trips.RepairWhenBroken(f.Movement.Player());
        // (Not in town, on a retreat or without a scroll.)
        var other = broken with { Id = new UnitId(62) };
        f.Scene.Inventory = new Inventory { Items = [other] };
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(3));
        f.Movement.Area = AreaId.RogueEncampment;
        f.Trips.RepairWhenBroken(f.Movement.Player());
        f.Movement.Area = AreaId.BloodMoor;
        Assert.Throws<NeedTownException>(() => f.Trips.RepairWhenBroken(f.Movement.Player()));
    }

    // ---- The pick-up (LootCollector) ----

    [Fact]
    public async Task Quest_items_go_first_then_the_nearest_and_each_picked_up_is_said()
    {
        var f = new Fixture();
        var gold = Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(70), Position = new Point(101, 100) };
        var staff = Ground(ItemId.StaffOfKings, ItemTypeCode.Quest, 1, 3) with { Id = new UnitId(71), Position = new Point(102, 101) };
        f.Scene.Inventory = new Inventory { Items = [gold, staff] };
        f.Navigation.OnClick = id =>
        {
            f.Scene.Inventory = f.Scene.Inventory with { Items = f.Scene.Inventory.Items.Where(i => i.Id != id).ToList() };
            return true;
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(["click Item 71 at 102,101", "click Item 70 at 101,100"], f.Navigation.Calls);
        Assert.Equal(["make room 1x3 (kept too)"], f.Rules.Calls);
        Assert.Equal(["Picked up StaffOfKings.", "Picked up Gold."], f.LootLines.Lines);
    }

    // (Khalim's Brain at their feet, broken off four times at 80 % of their life: run4451 18:57:02-18:57:07, 29 December 2026.)
    [Theory]
    [InlineData(ItemId.StaffOfKings, ItemTypeCode.Quest, true)]
    [InlineData(ItemId.Gold, ItemTypeCode.Gold, false)] // it waits
    [InlineData(ItemId.FalRune, "rune", false)] // so does a treasure
    public async Task A_quest_item_is_picked_up_under_blows_other_loot_waits(ItemId what, string type, bool taken)
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = [Ground(what, type, 1, 1) with { Id = new UnitId(71), Position = new Point(102, 101) }] };
        f.Navigation.OnClick = id =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        f.Vitals.Add(f.Clock.Time.GetUtcNow().UtcDateTime, 100);
        f.Movement.Life = 85;
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(taken, f.Navigation.Calls.Count > 0);
        Assert.Contains(f.LootLines.Lines, l => l.Contains(taken ? "Picked up" : "their life fell by 15%"));
    }

    // (The Scroll of Inifuss left lying beside the character for a minute, the bag full and no monster about: run4317 06:17:57-06:18:57, 28 December 2026.)
    [Theory]
    [InlineData(ItemId.ScrollOfInifuss, 2, 2)]
    [InlineData(ItemId.HoradricStaff, 1, 4)]
    public async Task Room_is_made_for_a_quest_item_at_once_no_trip_to_town_asked_for_first(ItemId quest, int width, int height)
    {
        var f = new Fixture();
        var item = Ground(quest, ItemTypeCode.Quest, width, height) with { Id = new UnitId(72), Position = new Point(102, 101) };
        f.Scene.Inventory = new Inventory { Items = [.. Fill(), item] };
        // (Nothing the character may drop makes it here: only then the trip to town.)
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory { Items = [item] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal($"make room {width}x{height} (kept too)", f.Rules.Calls.FirstOrDefault());
    }

    [Fact]
    public async Task The_quest_s_own_item_is_fetched_from_far_off_other_loot_is_not()
    {
        var f = new Fixture();
        var gold = Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(70), Position = new Point(130, 100) };
        var hammer = Ground(ItemId.HellforgeHammer, "hamm", 2, 3) with { Id = new UnitId(71), Position = new Point(140, 110) };
        f.Scene.Inventory = new Inventory { Items = [gold, hammer] };
        await f.Loot.PickUpNearbyAsync(); // (neither is in the 15 of the pick-up, and no quest wants the hammer)
        Assert.Empty(f.Navigation.Calls);
        f.Loot.KeepQuestItem(ItemId.HellforgeHammer);
        // (The walk there, which nothing moves them on here.)
        var walk = await Assert.ThrowsAsync<NavigationStuckException>(() => f.Loot.PickUpNearbyAsync());
        Assert.EndsWith($"on the way to {new Point(140, 110)}.", walk.Message);
    }

    [Fact]
    public async Task A_rare_rune_is_fetched_from_far_off_a_common_one_is_not()
    {
        var f = new Fixture();
        var (ko, fal) = (Ground(ItemId.KoRune, "rune", 1, 1) with { Id = new UnitId(70), Position = new Point(130, 100) }, Ground(ItemId.FalRune, "rune", 1, 1) with { Id = new UnitId(71), Position = new Point(140, 110) });
        f.Scene.Inventory = new Inventory { Items = [ko] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Scene.Inventory = new Inventory { Items = [ko, fal] };
        // (The walk there, which nothing moves them on here.)
        var walk = await Assert.ThrowsAsync<NavigationStuckException>(() => f.Loot.PickUpNearbyAsync());
        Assert.EndsWith($"on the way to {new Point(140, 110)}.", walk.Message);
    }

    [Fact]
    public void A_rare_rune_left_on_a_retreat_is_come_back_for_a_common_one_is_not()
    {
        var owed = new D2Dotnet.Automation.Quests.OwedLoot();
        var (ko, fal) = (Ground(ItemId.KoRune, "rune", 1, 1), Ground(ItemId.FalRune, "rune", 1, 1) with { Position = new Point(140, 110) });
        Assert.Null(owed.OweRune(AreaId.JailLevel1, [ko, fal with { Location = ItemLocation.Inventory }]));
        Assert.Equal(fal, owed.OweRune(AreaId.JailLevel1, [ko, fal]));
        Assert.Equal((AreaId.JailLevel1, fal.Position), (owed.Drop!.Area, owed.Drop.At));
    }

    // (run3945 19:45:41-19:45:48, 23 December 2026: a scroll across a stone bench, two steps off, clicked nine times and left.)
    [Fact]
    public async Task An_item_across_a_bench_is_walked_round_to_and_clicked_from_here_when_there_is_no_way_round()
    {
        static MapGrid Benched(int top, int bottom)
        {
            var cells = new ushort[200 * 200];
            for (var y = top; y < bottom; y++)
                cells[y * 200 + 101] = CollisionMap.BlockPlayer;
            return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        }

        var f = new Fixture();
        f.Movement.Grid = Benched(97, 104);
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(102, 100) }] };
        // (Off to the bench's end, though nothing moves them on here.)
        await f.Loot.PickUpNearbyAsync();
        // (Both ends are as near.)
        Assert.Contains(f.Movement.Calls, c => c is "aim 100,96" or "aim 100,104");

        f = new Fixture();
        f.Movement.Grid = Benched(0, 200);
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(102, 100) }] };
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Single(f.Navigation.Calls);
        Assert.DoesNotContain(f.Movement.Calls, c => c.StartsWith("aim", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_is_picked_up_with_a_monster_close_that_the_character_can_hurt()
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(101, 100) }] };
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        f.Movement.Enemy = true;
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Rules.Immune = true;
        await f.Loot.PickUpNearbyAsync();
        Assert.Single(f.Navigation.Calls);
    }

    [Fact]
    public async Task An_item_a_monster_stands_over_waits_though_none_is_near_them()
    {
        var f = new Fixture();
        // (12 off them: past the 10 round them, 2 from the gold.)
        f.Movement.Enemy = true;
        f.Movement.EnemyAway = 12;
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(110, 100) }] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Navigation.Calls);
        Assert.Empty(f.Loot.Ignored);
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(101, 100) }] };
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Single(f.Navigation.Calls);
    }

    // (run4021 19:46:12, 24 December 2026: a plain Broad Sword wanted for Spirit, forgotten once the character had stepped off.)
    [Fact]
    public async Task A_wanted_item_passed_over_for_the_monsters_over_it_is_fetched_from_further_off_once_they_are_gone()
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare) with { Id = new UnitId(91), Position = new Point(110, 100) };
        var other = ring with { Id = new UnitId(92), Position = new Point(130, 100) };
        f.Movement.Enemy = true;
        f.Movement.EnemyAway = 12;
        f.Scene.Inventory = new Inventory { Items = [ring] };
        await f.Loot.PickUpNearbyAsync();
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Navigation.Calls);
        Assert.Single(f.LootLines.Lines, l => l.Contains("is wanted, with monsters over it", StringComparison.Ordinal));

        // They are gone, and it lies 30 off now; another that far off, never seen from near, is none of the pick-up's.
        f.Movement.Enemy = false;
        f.Scene.Inventory = new Inventory { Items = [other] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Loot.Ignored);
        f.Scene.Inventory = new Inventory { Items = [ring with { Position = new Point(130, 100) }] };
        // (The walk there is begun, and given up: nothing moves them on here.)
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal([ring.Id], f.Loot.Ignored);
    }

    [Fact]
    public async Task An_item_that_stays_is_tried_three_times_then_left_for_good_and_a_quest_item_never()
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1) with { Id = new UnitId(80), Position = new Point(101, 100) };
        f.Scene.Inventory = new Inventory { Items = [ring] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(3, f.Navigation.Calls.Count(c => c.StartsWith("click", StringComparison.Ordinal)));
        Assert.Contains(new UnitId(80), f.Loot.Ignored);
        Assert.Contains($"failure: Could not pick up Ring at {new Point(101, 100)} (clicked, but it stayed).", f.Navigation.Calls);

        var g = new Fixture();
        var scroll = Ground(ItemId.ScrollOfInifuss, ItemTypeCode.Quest, 1, 1) with { Id = new UnitId(81), Position = new Point(101, 100) };
        g.Scene.Inventory = new Inventory { Items = [scroll] };
        await g.Loot.PickUpNearbyAsync();
        Assert.Empty(g.Loot.Ignored);
        Assert.Contains($"failure: Could not pick up ScrollOfInifuss at {new Point(101, 100)}; trying again later.", g.Navigation.Calls);
    }

    [Fact]
    public async Task Gold_never_under_the_cursor_gets_a_plain_low_click()
    {
        var f = new Fixture();
        var gold = Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(90), Position = new Point(103, 100) };
        f.Scene.Inventory = new Inventory { Items = [gold] };
        f.Navigation.OnClick = _ => false;
        f.Input.OnLeftClick = () => f.Scene.Inventory = new Inventory();
        await f.Loot.PickUpNearbyAsync();
        Assert.Contains("aim 103,100", f.Movement.Calls);
        Assert.Equal(1, f.Input.LeftClicks);
    }

    // (run4392 00:39:31, 29 December 2026: gold and a Sun Spirit nearer to the portal took the room of a base of the mercenary's.)
    [Theory]
    [InlineData(103)]
    [InlineData(120)] // past the reach of any other find: run4515 14:12:56, 30 December 2026
    public async Task What_the_character_went_to_town_to_make_room_for_is_picked_up_before_what_lies_nearer(int x)
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare) with { Id = new UnitId(91), Position = new Point(x, 100) };
        var (again, gold) = (ring with { Id = new UnitId(92) }, Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(93), Position = new Point(101, 100) });
        f.Scene.Inventory = new Inventory { Items = [.. Fill(), ring] };
        f.Portals.Back = true;
        f.Rules.OnSellingVisit = () => f.Scene.Inventory = new Inventory { Items = [again, gold] };
        List<UnitId> clicked = [];
        f.Navigation.OnClick = id =>
        {
            clicked.Add(id);
            f.Scene.Inventory = new Inventory { Items = [.. f.Scene.Inventory.Items.Where(i => i.Id != id)] };
            return true;
        };
        await f.Loot.IsWantedAsync(ring, f.Movement.Player(), f.Scene.Inventory);
        await f.Loot.PickUpNearbyAsync();
        // (The walk to one farther off is begun, and given up: nothing moves them on here.)
        Assert.Equal(x > 103 ? [gold.Id] : [again.Id, gold.Id], clicked);
        Assert.Equal(x > 103 ? [again.Id] : [], f.Loot.Ignored);
    }

    // (A Full Rejuvenation Potion inside their own Bone Prison: run4562 02:26:05, 31 December 2026.)
    [Theory]
    [InlineData(104, false)]
    [InlineData(150, true)] // nowhere near: something else is in the way
    public async Task What_standing_bones_keep_them_from_is_not_left_for_good(int bones, bool left)
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(94), Position = new Point(110, 100) }] };
        f.Movement.More.Add(new Monster { Id = new UnitId(120), Class = MonsterId.BonePrison, Position = new Point(bones, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(left ? [new UnitId(94)] : [], f.Loot.Ignored);
    }

    [Fact]
    public async Task An_ignored_item_is_never_picked_up_and_a_full_find_sells_on_the_way()
    {
        var f = new Fixture();
        var ring = Ground(ItemId.Ring, "ring", 1, 1, ItemQuality.Rare) with { Id = new UnitId(91), Position = new Point(101, 100) };
        f.Loot.Ignore(ring.Id);
        f.Scene.Inventory = new Inventory { Items = [ring] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Empty(f.Navigation.Calls);

        var g = new Fixture();
        g.Scene.Inventory = new Inventory { Items = [.. Fill(), ring] };
        g.Portals.Back = true;
        g.Rules.OnSellingVisit = () => g.Scene.Inventory = new Inventory { Items = [ring] };
        Assert.True(await g.Loot.IsWantedAsync(ring, g.Movement.Player(), g.Scene.Inventory));
        Assert.Equal(["selling visit"], g.Rules.Calls);
    }

    [Fact]
    public async Task Quest_items_lying_about_are_walked_to_and_picked_up()
    {
        var f = new Fixture();
        var staff = Ground(ItemId.HoradricStaff, ItemTypeCode.Quest, 1, 4) with { Id = new UnitId(92), Position = new Point(101, 101) };
        f.Scene.Inventory = new Inventory { Items = [staff] };
        f.Navigation.OnClick = id =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        await f.Loot.RecoverQuestItemsAsync();
        Assert.Contains(ItemId.HoradricStaff, f.Loot.QuestItems);
        Assert.Equal($"The HoradricStaff lies at {new Point(101, 101)}: picking it up.", f.LootLines.Lines[0]);
        Assert.Contains("click Item 92 at 101,101", f.Navigation.Calls);
    }

    // ---- The objects (ObjectInteractor) ----

    [Fact]
    public async Task An_object_is_clicked_through_memory_and_what_it_should_do_waited_for()
    {
        var f = new Fixture();
        var chest = new GameObject { Id = new UnitId(100), Class = ObjectId.LargeChestRight, Position = new Point(102, 100), IsSelectable = true };
        f.Scene.Objects.Add(chest);
        var opened = false;
        f.Navigation.OnClick = _ =>
        {
            opened = true;
            return true;
        };
        Assert.True(await f.Objects.UseObjectAsync(ObjectId.LargeChestRight, until: () => opened));
        Assert.Equal([$"click Object:{(int)ObjectId.LargeChestRight} 100 at 102,100"], f.Navigation.Calls);
    }

    // (A chest in the cell next door, clicked twice through the wall before the walk round to it: run4387 22:41:34, 28 December 2026.)
    [Theory]
    [InlineData(97, 104, true)] // a wall with a way round it
    [InlineData(0, 200, false)] // one without: clicked from where the character stands, as what stands in a wall is
    [InlineData(0, 0, false)]
    public async Task An_object_behind_a_wall_is_walked_round_to_before_it_is_clicked(int top, int bottom, bool walked)
    {
        var cells = new ushort[200 * 200];
        for (var y = top; y < bottom; y++)
            cells[y * 200 + 101] = CollisionMap.BlockPlayer | CollisionMap.BlockSight | CollisionMap.MissileBarrier;
        var f = new Fixture();
        f.Movement.Grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.LargeChestRight, Position = new Point(102, 100), IsSelectable = true });
        var (opened, walkedFirst) = (false, false);
        f.Navigation.OnClick = _ =>
        {
            walkedFirst = f.Movement.Calls.Any(c => c.StartsWith("aim", StringComparison.Ordinal));
            return opened = true;
        };

        await Record.ExceptionAsync(() => f.Objects.UseObjectAsync(ObjectId.LargeChestRight, until: () => opened));

        Assert.Equal(walked, walkedFirst || !opened && f.Movement.Calls.Any(c => c.StartsWith("aim", StringComparison.Ordinal)));
    }

    // (The portal to the Arcane Sanctuary: a click opens it, those while it opens are lost, and one more goes through it.)
    [Fact]
    public async Task A_portal_that_opens_on_the_click_is_clicked_again_once_it_is_open()
    {
        var f = new Fixture();
        var portal = new GameObject { Id = new UnitId(100), Class = ObjectId.ArcaneSanctuaryPortal, Position = new Point(102, 100), IsSelectable = true };
        f.Scene.Objects.Add(portal);
        var clicks = 0;
        f.Navigation.OnClick = _ =>
        {
            clicks++;
            f.Scene.Objects[^1] = portal with { Mode = 2, IsSelectable = false };
            return true;
        };
        Assert.True(await f.Objects.UseObjectAsync(ObjectId.ArcaneSanctuaryPortal, until: () => clicks == 2));
        Assert.Equal(2, clicks);
        Assert.DoesNotContain(f.Navigation.Calls, c => c.Contains("walk", StringComparison.Ordinal));
    }

    // (On a gate's other side after a fight on the way, two steps from it: 12 s back towards the spot set out for, through the gate; run4217 04:21:37, 27 December 2026.)
    [Fact]
    public async Task The_walk_up_to_an_object_is_over_wherever_the_character_is_near_enough_to_click_it()
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.LargeChestRight, Position = new Point(120, 100), IsSelectable = true });
        List<bool> over = [];
        var objects = new ObjectInteractor(f.Movement.Heart, f.Movement, f.Movement, f.Navigation, f.Navigation, f.Navigation, f.Navigation.Proof, RecordingBus.Of(command =>
        {
            var until = ((WalkTo)command).Until!;
            over.Add(until());
            f.Movement.At = new Point(122, 100); // (a fight's hop, past it)
            over.Add(until());
        }), f.Scene.Reader, new GameDatabase(new NoFiles()), f.Clock, f.ObjectLines);
        Assert.True(await objects.UseObjectAsync(ObjectId.LargeChestRight, until: () => over.Count == 2));
        Assert.Equal([false, true], over);
    }

    // (Two seconds of keys into the loading screen of Nihlathak's Temple; run4667 11:11:19, 2 January 2027.)
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task The_loading_screen_behind_an_object_that_leads_elsewhere_is_waited_out(bool leads, int waits)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.Harrogath;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.PermanentTownPortal, Position = new Point(101, 100), IsSelectable = true });
        var loading = new Loading();
        var objects = new ObjectInteractor(f.Movement.Heart, f.Movement, f.Movement, f.Navigation, f.Navigation, f.Navigation, f.Navigation.Proof, RecordingBus.Of(_ => { }),
            f.Scene.Reader, new GameDatabase(new NoFiles()), f.Clock, f.ObjectLines) { Transitions = loading };
        Assert.True(await objects.UseObjectAsync(ObjectId.PermanentTownPortal, until: () =>
        {
            if (leads)
                f.Movement.Area = AreaId.NihlathaksTemple;
            return true;
        }));
        Assert.Equal(waits, loading.Waits);
    }

    private sealed class Loading : D2Dotnet.Automation.Navigation.IAreaTransitionWaiter
    {
        public int Waits { get; private set; }

        public Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default)
        {
            Waits++;
            return Task.CompletedTask;
        }
    }

    // (Seven seconds of casting beyond Anya's portal, the dead there coming; run4409 06:49:54, 29 December 2026.)
    [Theory]
    [InlineData(AreaId.Harrogath, ObjectId.PermanentTownPortal, true)]
    [InlineData(AreaId.Harrogath, ObjectId.LargeChestRight, false)]
    [InlineData(AreaId.ArcaneSanctuary, ObjectId.PermanentTownPortal, false)]
    public async Task What_can_be_cast_in_town_is_cast_before_a_red_portal_out_of_it(AreaId area, ObjectId kind, bool cast)
    {
        var f = new Fixture();
        f.Movement.Area = area;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = kind, Position = new Point(101, 100), IsSelectable = true });
        var casts = 0;
        var objects = new ObjectInteractor(f.Movement.Heart, f.Movement, f.Movement, f.Navigation, f.Navigation, f.Navigation, f.Navigation.Proof, RecordingBus.Of(_ => { }),
            f.Scene.Reader, new GameDatabase(new NoFiles()), f.Clock, f.ObjectLines)
        {
            Ready = _ =>
            {
                casts++;
                return Task.CompletedTask;
            },
        };
        Assert.True(await objects.UseObjectAsync(kind, until: () => true));
        Assert.Equal(cast ? 1 : 0, casts);
    }

    // (Fourteen clicks at Harrogath's waypoint and gate, none answered until the buttons were let go of; run4694 16:26:01-16:26:28, 2 January 2027.)
    [Fact]
    public async Task The_buttons_are_let_go_of_when_click_after_click_moves_nothing()
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.LargeChestRight, Position = new Point(103, 100), IsSelectable = true });
        f.Movement.Mode = 1;
        var held = new Buttons();
        var objects = new ObjectInteractor(f.Movement.Heart, f.Movement, f.Movement, f.Navigation, f.Navigation, f.Navigation, f.Navigation.Proof, RecordingBus.Of(_ => { }),
            f.Scene.Reader, new GameDatabase(new NoFiles()), f.Clock, f.ObjectLines) { Held = held };
        Assert.True(await objects.UseObjectAsync(ObjectId.LargeChestRight, until: () => held.LetGo > 0));
        Assert.Equal(1, held.LetGo);
        // (Two in vain, and the next is answered.)
        Assert.Equal(3, f.Navigation.Calls.Count(c => c.StartsWith("click", StringComparison.Ordinal)));
    }

    private sealed class Buttons : IButtonHold
    {
        public int LetGo { get; private set; }

        public IDisposable HoldRight() => throw new NotSupportedException();

        public void HoldLeft(TimeSpan length) => throw new NotSupportedException();

        public void LetGoOfHeld() => LetGo++;

        public void FollowHeld() => throw new NotSupportedException();
    }

    [Fact]
    public async Task An_object_out_of_sight_with_no_preset_is_a_failure()
    {
        var f = new Fixture();
        Assert.False(await f.Objects.UseObjectAsync(ObjectId.LargeChestRight));
        Assert.Equal(["failure: No LargeChestRight in sight."], f.Navigation.Calls);
    }

    [Fact]
    public async Task Of_two_objects_of_a_kind_the_one_asked_for_is_clicked()
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(101), Class = ObjectId.LargeChestRight, Position = new Point(101, 100), IsSelectable = true });
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(102), Class = ObjectId.LargeChestRight, Position = new Point(103, 100), IsSelectable = true });
        Assert.True(await f.Objects.UseObjectAsync(ObjectId.LargeChestRight, only: new UnitId(102)));
        Assert.Equal([$"click Object:{(int)ObjectId.LargeChestRight} 102 at 103,100"], f.Navigation.Calls);
    }

    [Fact]
    public void The_preset_of_an_object_is_where_the_level_places_it()
    {
        var f = new Fixture();
        Assert.Equal(f.Navigation.Act[AreaId.BloodMoor].ToWorld(new Point(5, 5)), f.Objects.PresetPosition(ObjectId.Act1WildernessWaypoint));
        Assert.Null(f.Objects.PresetPosition(ObjectId.LargeChestRight));
    }

    // ---- The NPCs (NpcInteractor) ----

    // (Atma came to meet them and was stepped back from and gone round for 7 s, as one in the way to where Atma had stood; run4633 00:02:55, 2 January 2027.)
    [Fact]
    public async Task The_walk_up_to_a_townsperson_is_over_once_they_have_come_up_themselves()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        Monster Akara(int x) => new() { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(x, 100) };
        f.Scene.Monsters.Add(Akara(120));
        List<bool> over = [];
        var npcs = new NpcInteractor(f.Movement.Heart, f.Movement, f.Navigation, f.Navigation, f.Navigation.Proof, RecordingBus.Of(command =>
        {
            var until = ((WalkTo)command).Until!;
            over.Add(until());
            f.Scene.Monsters[0] = Akara(103);
            over.Add(until());
        }), new Traveler(f.Movement.Heart, f.Navigation, []), f.Scene.Reader, f.Input, f.Clock, f.Reporter!, f.NpcLines);
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
            return true;
        };
        f.Input.OnKey = _ => f.Scene.Menus = default;
        Assert.True(await npcs.TalkToAsync(MonsterId.Akara));
        Assert.Equal([false, true], over);
    }

    [Fact]
    public async Task A_dialog_opens_on_the_click_and_closes_with_escape()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(103, 100) });
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
            return true;
        };
        f.Input.OnKey = key =>
        {
            if (key == VirtualKeys.Escape)
                f.Scene.Menus = default;
        };
        Assert.True(await f.Npcs.TalkToAsync(MonsterId.Akara));
        Assert.Equal([$"click Npc:{(int)MonsterId.Akara} 110 at 103,100"], f.Navigation.Calls);
        Assert.Equal([VirtualKeys.Escape], f.Input.Keys);
        // (Their menu up, no speech began: closed at once, never held open for a speech's length.)
        Assert.DoesNotContain("TalkTo", f.Clock.Waits);
    }

    // (Tyrael's speech after Duriel cut at 25 s, the text still coming, and the quest not counted: run3862 17:54:22, 22 December 2026.)
    [Theory]
    [InlineData(25, 38, 38)] // (the quest moves on after 38 s: heard until then)
    [InlineData(25, 10, 25)] // (it moved on meanwhile: no longer than asked)
    [InlineData(25, 999, 60)] // (it never does: a minute at most)
    [InlineData(6, 999, 6)] // (a speech nothing waits for)
    public async Task A_speech_its_quest_waits_for_is_heard_until_the_quest_moves_on(int speech, int movesAfter, int heard)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        f.Movement.Mode = 1; // (standing still beside them with no menu: their speech began)
        f.Scene.Quests[QuestId.Act2TheSevenTombs] = QuestStatus.QuestInitiated;
        DateTimeOffset? began = null;
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Waits[^1].StartsWith("TalkTo", StringComparison.Ordinal))
                began ??= f.Clock.Time.GetUtcNow() - TimeSpan.FromSeconds(speech);
            if (began is { } from && f.Clock.Time.GetUtcNow() - from >= TimeSpan.FromSeconds(movesAfter))
                f.Scene.Quests[QuestId.Act2TheSevenTombs] = QuestStatus.RewardPending;
        };
        Assert.True(await f.Npcs.TalkToAsync(MonsterId.Akara, speech));
        Assert.InRange((f.Clock.Time.GetUtcNow() - began!.Value).TotalSeconds, heard - 0.1, heard + 1);
    }

    [Fact]
    public async Task A_dialog_that_never_opens_is_a_failure_with_a_screenshot_each_try()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(111), Class = MonsterId.Kashya, Position = new Point(103, 100) });
        // (Standing still beside them: each click is taken for a speech begun, so the character clicks again from where the character stands.)
        f.Movement.Mode = 1;
        Assert.False(await f.Npcs.OpenDialogAsync(MonsterId.Kashya));
        Assert.Equal(4, f.Navigation.Moments.Count(c => c == "Kashya-no-dialog"));
        Assert.Contains("failure: Could not open Kashya's dialog.", f.Navigation.Calls);
    }

    // (A greeting taken for a click not taken, 0.3 s at every NPC with one to give; Asheara's, run3958 22:25:15.)
    [Fact]
    public async Task A_speech_seen_by_its_panel_is_clicked_away_at_once_for_the_menu()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        f.Navigation.OnClick = _ =>
        {
            if (f.Scene.Panels.Remove("ScrollSpeechPanel"))
                f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
            else
                f.Scene.Panels.UnionWith(["NpcDialogPanel", "ScrollSpeechPanel"]);
            return true;
        };
        var began = f.Clock.Time.GetUtcNow();
        Assert.True(await f.Npcs.OpenDialogAsync(MonsterId.Akara));
        Assert.Equal(2, f.Navigation.Calls.Count(c => c.StartsWith("click", StringComparison.Ordinal)));
        Assert.InRange((f.Clock.Time.GetUtcNow() - began).TotalMilliseconds, 0, 200);
    }

    // (Fara, 4,1 away and not walked up to: 4 s on a click not taken; run4439 15:28:00-15:28:04, 29 December 2026.)
    [Fact]
    public async Task A_click_not_taken_from_where_the_character_need_not_walk_up_is_known_at_once()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(104, 101) });
        var clicks = 0;
        f.Navigation.OnClick = _ =>
        {
            if (++clicks == 2)
                f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
            return true;
        };
        var began = f.Clock.Time.GetUtcNow();
        Assert.True(await f.Npcs.OpenDialogAsync(MonsterId.Akara));
        Assert.Equal(2, clicks);
        Assert.InRange((f.Clock.Time.GetUtcNow() - began).TotalMilliseconds, 0, 1000);
    }

    // (Anya, run4144 04:24:52-53, 26 December 2026: the speech's panel still up as the click that ended it was looked at, and the next click shut the menu.)
    [Fact]
    public async Task A_speech_on_its_way_out_is_not_clicked_again()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        DateTimeOffset? shut = null;
        f.Navigation.OnClick = _ =>
        {
            if (f.Scene.Panels.Contains("ScrollSpeechPanel"))
                shut ??= f.Clock.Time.GetUtcNow() + TimeSpan.FromMilliseconds(120);
            else
                f.Scene.Panels.UnionWith(["NpcDialogPanel", "ScrollSpeechPanel"]);
            return true;
        };
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Time.GetUtcNow() >= shut && f.Scene.Panels.Remove("ScrollSpeechPanel"))
                f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
        };
        Assert.True(await f.Npcs.OpenDialogAsync(MonsterId.Akara));
        Assert.Equal(2, f.Navigation.Calls.Count(c => c.StartsWith("click", StringComparison.Ordinal)));
    }

    // (Cain with two finds to identify, run4148 06:17:39-41, 26 December 2026: two speeches and a click that only shut one took all four tries.)
    [Fact]
    public async Task An_NPC_with_two_things_to_say_is_clicked_until_their_menu_and_one_who_never_stops_is_given_up()
    {
        foreach (var endless in new[] { false, true })
        {
            var f = new Fixture();
            f.Movement.Area = AreaId.RogueEncampment;
            f.Movement.Mode = 1;
            f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
            var clicks = 0;
            f.Navigation.OnClick = _ =>
            {
                clicks++;
                if (endless || clicks is 1 or 2 or 4)
                    f.Scene.Panels.UnionWith(["NpcDialogPanel", "ScrollSpeechPanel"]);
                else
                    f.Scene.Panels.ExceptWith(["NpcDialogPanel", "ScrollSpeechPanel"]);
                if (!endless && clicks == 5)
                    f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
                return true;
            };
            Assert.Equal(!endless, await f.Npcs.OpenDialogAsync(MonsterId.Akara));
            Assert.Equal(endless ? 8 : 5, clicks);
        }
    }

    // (Meshif's after Duriel, "Sail East" in sight and no flag for it: clicked away three times, run3958 22:20:20.)
    [Fact]
    public async Task A_menu_whose_flag_never_comes_is_known_by_its_panel()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        f.Navigation.OnClick = _ => f.Scene.Panels.Add("NpcDialogPanel");
        Assert.True(await f.Npcs.OpenDialogAsync(MonsterId.Akara));
        Assert.Single(f.Navigation.Calls, c => c.StartsWith("click", StringComparison.Ordinal));
    }

    // (How long a speech runs is seen by its panel: 25 s asked for, over after 7.)
    [Fact]
    public async Task A_speech_is_listened_to_until_its_panel_is_gone()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        var began = f.Clock.Time.GetUtcNow();
        f.Navigation.OnClick = _ => { f.Scene.Panels.UnionWith(["NpcDialogPanel", "ScrollSpeechPanel"]); return true; };
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Time.GetUtcNow() - began > TimeSpan.FromSeconds(7))
                f.Scene.Panels.Clear();
        };
        Assert.True(await f.Npcs.TalkToAsync(MonsterId.Akara, 25));
        Assert.InRange((f.Clock.Time.GetUtcNow() - began).TotalSeconds, 7, 8);
    }

    // (Ormus's over the Gidbinn: the quest read before the speech was over, run3962 23:07:02. Drognan's, listened to for 6 s first and its quest
    // moved on as it was clicked away: run3985 09:20:17, 24 December 2026.)
    [Fact]
    public async Task A_speech_nothing_waits_for_is_clicked_away_at_once_and_its_quest_waited_for()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Mode = 1;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(110), Class = MonsterId.Akara, Position = new Point(102, 100) });
        var began = f.Clock.Time.GetUtcNow();
        f.Navigation.OnClick = _ =>
        {
            if (f.Scene.Panels.Remove("ScrollSpeechPanel"))
            {
                f.Scene.Menus = f.Scene.Menus with { NpcInteract = true };
                f.Scene.Quests[QuestId.Act2TaintedSun] = QuestStatus.RewardGranted;
            }
            else
            {
                f.Scene.Panels.UnionWith(["NpcDialogPanel", "ScrollSpeechPanel"]);
            }

            return true;
        };
        Assert.True(await f.Npcs.TalkToAsync(MonsterId.Akara, 6));
        Assert.Contains(f.NpcLines.Lines, l => l.StartsWith("Akara's speech clicked away: a quest moved on", StringComparison.Ordinal));
        Assert.DoesNotContain("ScrollSpeechPanel", f.Scene.Panels);
        Assert.InRange((f.Clock.Time.GetUtcNow() - began).TotalSeconds, 0, 1);
    }

    [Fact]
    public async Task A_click_that_began_a_quest_speech_is_enough_when_asked()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Scene.Monsters.Add(new Monster { Id = new UnitId(112), Class = MonsterId.Akara, Position = new Point(102, 100) });
        // (Standing still beside them with no menu after more than a second: their speech began.)
        f.Movement.Mode = 1;
        Assert.True(await f.Npcs.OpenDialogAsync(MonsterId.Akara, speechIsEnough: true));
        Assert.Contains("Akara: the click began their speech; it is not clicked again for the menu.", f.NpcLines.Lines);
        Assert.Contains("listening to Akara", f.Reporter!.Told);
    }

    [Fact]
    public async Task Closing_a_dialog_presses_escape_while_a_menu_or_shop_is_open_three_times_at_most()
    {
        var f = new Fixture();
        f.Scene.Menus = new OpenMenus { NpcShop = true };
        await f.Npcs.CloseDialogAsync();
        Assert.Equal([VirtualKeys.Escape, VirtualKeys.Escape, VirtualKeys.Escape], f.Input.Keys);
        var g = new Fixture();
        await g.Npcs.CloseDialogAsync();
        Assert.Empty(g.Input.Keys);
    }

    // ---- The cinematics ----

    [Fact]
    public async Task A_cinematic_is_skipped_every_three_seconds_until_the_character_is_there()
    {
        var f = new Fixture();
        f.Clock.OnWait = () =>
        {
            if (f.Input.Keys.Count == 3)
                f.Movement.Area = AreaId.LutGholein;
        };
        Assert.True(await f.Cinematics.WaitThroughCinematicAsync(AreaId.LutGholein));
        Assert.Equal([0x20, KeyInput.LeftHeld, 0x20], f.Input.Keys);
        Assert.Equal(1, f.Input.LetGo); // (else the character may stand in the town with no move key taken: run3972 01:17:58)
    }

    [Fact]
    public async Task Space_under_the_loading_flag_and_a_cinematic_that_never_ends_times_out()
    {
        var f = new Fixture();
        f.Scene.Menus = new OpenMenus { LoadingScreen = true };
        f.Movement.Area = AreaId.LutGholein;
        Assert.False(await f.Cinematics.WaitThroughCinematicAsync(AreaId.LutGholein, seconds: 10));
        Assert.NotEmpty(f.Input.Keys);
        Assert.True(await f.Cinematics.WaitThroughCinematicAsync(AreaId.LutGholein, seconds: 10, done: () => true));
    }

    // (The films that close Act 1 and Act 2 take no key, 210 and 275 s each: run3853, 22 December 2026; the left button held ended the one
    // into Lut Gholein, run3902 08:58:46. No Shift: held in the loading screen behind a film, not one step in Harrogath after it, run3883.)
    [Fact]
    public async Task A_film_that_takes_no_space_is_held_the_left_button_in_turn_with_it()
    {
        var f = new Fixture();
        f.Scene.Menus = new OpenMenus { LoadingScreen = true };
        f.Movement.Area = AreaId.LutGholein;
        await f.Cinematics.WaitThroughCinematicAsync(AreaId.LutGholein, seconds: 4);
        Assert.Equal([0x20, KeyInput.LeftHeld, 0x20, KeyInput.LeftHeld], f.Input.Keys);
    }

    [Fact]
    public async Task No_space_while_a_dialog_is_open()
    {
        var f = new Fixture();
        f.Scene.Menus = new OpenMenus { NpcInteract = true };
        Assert.False(await f.Cinematics.WaitThroughCinematicAsync(AreaId.LutGholein, seconds: 10));
        Assert.Empty(f.Input.Keys);
    }

    [Fact]
    public async Task The_arrival_cinematic_is_skipped_until_the_loading_flag_goes_down()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.LutGholein;
        f.Scene.Menus = new OpenMenus { LoadingScreen = true };
        f.Clock.OnWait = () =>
        {
            if (f.Input.Keys.Count == 2)
                f.Scene.Menus = new OpenMenus();
        };
        await f.Cinematics.SkipArrivalAsync();
        Assert.Equal([0x20, KeyInput.LeftHeld], f.Input.Keys);
    }

    // ---- The chests and shrines (ShrineUser) ----

    [Theory]
    [InlineData(ShrineType.ExperienceShrine, 100, 100, null, true)]
    [InlineData(ShrineType.ExperienceShrine, 100, 100, StateId.ShrineExperience, false)]
    [InlineData(ShrineType.SkillShrine, 100, 100, null, true)]
    [InlineData(ShrineType.SkillShrine, 100, 100, StateId.ShrineArmor, false)]
    [InlineData(ShrineType.ManaRegenShrine, 100, 50, StateId.ShrineArmor, true)]
    [InlineData(ShrineType.ManaRegenShrine, 100, 50, StateId.ShrineExperience, false)]
    [InlineData(ShrineType.HealthShrine, 80, 100, null, false)]
    [InlineData(ShrineType.HealthShrine, 70, 100, null, true)]
    [InlineData(ShrineType.ManaShrine, 100, 70, null, true)]
    [InlineData(ShrineType.RefillShrine, 100, 100, null, false)]
    [InlineData(ShrineType.RefillShrine, 100, 60, null, true)]
    [InlineData(ShrineType.GemShrine, 100, 100, StateId.ShrineExperience, true)]
    [InlineData(ShrineType.FireShrine, 10, 10, null, false)]
    [InlineData(ShrineType.MonsterShrine, 100, 100, null, false)]
    public void A_shrine_is_used_only_when_it_helps_now(ShrineType shrine, int life, int mana, StateId? blessing, bool helps)
    {
        var character = FakeGame.Alive(AreaId.BloodMoor) with
        {
            Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100), new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 100)]),
            States = blessing is { } state ? [state] : [],
        };
        Assert.Equal(helps, ShrineUser.Helps(shrine, character));
    }

    [Fact]
    public async Task An_experience_shrine_goes_before_a_nearer_chest_and_each_is_used_once()
    {
        var f = new Fixture();
        Opens(f);
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(120), Class = ObjectId.LargeChestRight, Position = new Point(101, 100), IsSelectable = true });
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(121), Class = ObjectId.Shrine, Position = new Point(104, 100), IsSelectable = true, Shrine = ShrineType.ExperienceShrine });
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Equal("Using a Experience Shrine.", f.ShrineLines.Lines[0]);
        await f.Shrines.UseNearbyObjectsAsync();
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Equal(2, f.Navigation.Calls.Count(c => c.StartsWith("click", StringComparison.Ordinal)));
        Assert.Contains($"click Object:{(int)ObjectId.LargeChestRight} 120 at 101,100", f.Navigation.Calls);
    }

    [Fact]
    public async Task Chests_wait_for_quiet_locked_ones_for_a_key_and_nothing_is_used_on_a_retreat_or_in_town()
    {
        var f = new Fixture();
        Opens(f);
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(122), Class = ObjectId.LargeChestRight, Position = new Point(101, 100), IsSelectable = true, InteractType = InteractType.Locked });
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Scene.Inventory = new Inventory { Items = [new Item { Id = new UnitId(123), Class = ItemId.Key, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 5)]) }] };
        await f.Shrines.UseNearbyObjectsAsync(shrinesOnly: true);
        Assert.Empty(f.Navigation.Calls);
        f.Navigation.Retreating = true;
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Navigation.Retreating = false;
        f.Movement.Enemy = true;
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Movement.Enemy = false;
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Single(f.Navigation.Calls);
        Assert.Equal("Opening a locked LargeChestRight.", f.ShrineLines.Lines[0]);
    }

    [Theory]
    [InlineData(ThreatGrade.Harmless, 2)]
    [InlineData(ThreatGrade.Danger, 0)]
    public async Task A_chest_is_opened_and_a_drop_picked_up_beside_what_is_no_danger(ThreatGrade grade, int clicks)
    {
        var f = new Fixture(grade);
        Opens(f);
        f.Movement.Enemy = true;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(122), Class = ObjectId.LargeChestRight, Position = new Point(101, 100), IsSelectable = true });
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, "gold", 1, 1)] };
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Equal(clicks > 0, f.Navigation.Calls.Any(c => c.StartsWith("click Object", StringComparison.Ordinal)));
        Assert.Equal(clicks > 0, f.Navigation.Calls.Any(c => c.StartsWith("click Item", StringComparison.Ordinal)));
    }

    // (Two extra strong Quill Rats from afar, 60 % to dead in 2.8 s: run4414 09:16:55, 29 December 2026.)
    [Theory]
    [InlineData(60, 2, true, true)]
    [InlineData(60, 1, true, true)]
    [InlineData(80, 2, true, false)]
    [InlineData(60, 5, false, false)]
    [InlineData(40, 2, false, true)]
    [InlineData(40, 1, false, false)]
    [InlineData(40, 0, false, false)]
    public void A_mercenary_loses_to_a_pack_below_half_their_life_and_to_an_elite_below_three_quarters(int life, int on, bool elite, bool loses) =>
        Assert.Equal(loses, D2Dotnet.Automation.World.MonsterQueries.LosesTo(life, on, elite));

    // (At full life the character picked up a Studded Leather while a dozen monsters took the mercenary from 43% to 8%: run3984 09:01:28, 24 December 2026.)
    [Theory]
    [InlineData(40, 0)]
    [InlineData(80, 2)]
    public async Task No_chest_or_drop_while_a_pack_is_on_a_mercenary_below_half_their_life(int life, int clicks)
    {
        var f = new Fixture(ThreatGrade.Harmless);
        Opens(f);
        (f.Movement.Enemy, f.Movement.MercenaryLife) = (true, life);
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(122), Class = ObjectId.LargeChestRight, Position = new Point(101, 100), IsSelectable = true });
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, "gold", 1, 1)] };
        await f.Shrines.UseNearbyObjectsAsync();
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(clicks > 0, f.Navigation.Calls.Any(c => c.StartsWith("click Object", StringComparison.Ordinal)));
        Assert.Equal(clicks > 0, f.Navigation.Calls.Any(c => c.StartsWith("click Item", StringComparison.Ordinal)));
    }

    // ---- Helpers ----

    private static MainPlayer Character() => FakeGame.Alive(AreaId.BloodMoor) with { Position = Here };

    private static PickupContext Context(IReadOnlyList<Item> carried, Belt? belt = null) =>
        new(Character(), new Inventory { Items = carried, Belt = belt ?? new Belt { Equipped = ItemId.Sash } }, null);

    private static ItemInfo Info(ItemId id, string type, int width, int height) => new(id, ItemKind.Misc, id.ToString(), "", "", "", "", "", type, width, height, 0, 0);

    private static Item Ground(ItemId id, string type, int width, int height, ItemQuality quality = ItemQuality.Normal) =>
        new() { Id = new UnitId(1000 + (uint)id), Class = id, Info = Info(id, type, width, height), Quality = quality, Location = ItemLocation.Ground, Position = Here };

    private static Item Potion(ItemId id, string type) => Ground(id, type, 1, 1);

    private static Item InBelt(ItemId id, string type, int column) =>
        new() { Id = new UnitId(2000 + (uint)column), Class = id, Info = Info(id, type, 1, 1), Location = ItemLocation.Belt, Position = new Point(column, 0) };

    private static Item Carried(ItemId id, string type, int x, int y) =>
        new() { Id = new UnitId(3000 + (uint)(y * 10 + x)), Class = id, Info = Info(id, type, 1, 1), Location = ItemLocation.Inventory, Position = new Point(x, y) };

    // The inventory filled with 1 by 1 gems, but for the cells given.
    private static List<Item> Fill(IEnumerable<(int X, int Y)>? except = null)
    {
        var free = (except ?? []).ToHashSet();
        return [.. from y in Enumerable.Range(0, 4) from x in Enumerable.Range(0, 10) where !free.Contains((x, y)) select Carried(ItemId.ChippedRuby, "gem", x, y)];
    }

    private static IEnumerable<(int X, int Y)> Block(int x, int y, int width, int height) =>
        from dy in Enumerable.Range(0, height) from dx in Enumerable.Range(0, width) select (x + dx, y + dy);

    private static GeneratedAct Act() => new()
    {
        Act = ActId.Act1,
        Levels =
        [
            new MapLevel { Id = AreaId.RogueEncampment, Bounds = new Rect(0, 0, 40, 40) },
            new MapLevel
            {
                Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 400, 400),
                Presets = [new PresetUnit(PresetKind.Object, (int)ObjectId.Act1WildernessWaypoint, new Point(5, 5))],
            },
        ],
    };

    /// <summary>The interaction's parts over the fakes, as the bot builds them (Bot.Interaction.cs).</summary>
    private sealed class Fixture
    {
        public HashSet<AreaId> BossLevels { get; } = [];

        public Fixture(ThreatGrade? threat = null)
        {
            // (What the monsters are to them, when the test says; else any near is too near, as before.)
            var engagement = threat is { } grade
                ? new Engagement(new Combat.EngagementTests.Says(() => grade), Movement.Queries(Rules), Rules.Field, Navigation) : null;
            Navigation.Act = Act();
            Scene = new Scene(Movement);
            var reader = Scene.Reader;
            var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(0x46, 0), default) };
            var reporter = Reporter = new TellingReporter(Clock.Time);
            var moves = new MovementTests.Input();
            var teleport = Movement.Teleport(new Caster(), moves, reader, Clock);
            var walking = Movement.Walk(moves, () => keys, reader, Clock, reporter);
            var doors = new DoorService(Movement.Heart, Movement, RecordingBus.Over(Navigation.Objects), reader, Clock);
            // (Stage 69, step 11: the walk's seam is retired; the errands the walk asks, nothing of them looked at here.)
            var errands = new WalkErrands("a spot");
            Walker? made = null;
            var walker = made = Movement.Walker = new Walker(Movement.Heart, Movement.Monsters, Movement.Panels, reader, Clock, reporter,
                Movement.Planner(new Window(), Clock), teleport, walking, new InterjectionRunner([]), doors,
                new StuckChain([new GiveUpStuckHandler(Movement.Heart, errands)]), errands.Roles(Movement, () => made!, Clock));
            var traveler = new Traveler(Movement.Heart, Navigation, []);
            Objects = new ObjectInteractor(Movement.Heart, Movement, Movement, Navigation, Navigation, Navigation, Navigation.Proof, RecordingBus.Over(walker), reader, new GameDatabase(new NoFiles()), Clock, ObjectLines);
            Npcs = new NpcInteractor(Movement.Heart, Movement, Navigation, Navigation, Navigation.Proof, RecordingBus.Over(walker), traveler, reader, Input, Clock, reporter, NpcLines);
            Cinematics = new Cinematics(reader, Input, Clock);
            Trips = new TownTripCheck(Movement.Heart, Navigation, Navigation, Rules.Field, new Lazy<IRepairBudget>(Rules), reader, Portals, RecordingBus.Over(Portals, Rules), Clock, TripLines) { BossLevels = BossLevels };
            Loot = new LootCollector(Movement.Heart, Movement, Movement, Movement.Queries(Rules), Movement, Navigation, Navigation, Navigation.Proof, RecordingBus.Of((command, ct) => command is MakeRoom room ? Rules.MakeRoomForAsync(room.Width, room.Height, room.DropKept, room.KeepPotions)
                    : walker.WalkToAsync(((WalkTo)command).Grid, ((WalkTo)command).Target, ((WalkTo)command).ArriveWithin, ((WalkTo)command).Fight, ((WalkTo)command).Until, ((WalkTo)command).What, ct)),
                reader, Input, Clock, reporter, Rules.Policy(), Trips, LootLines) { Engagement = engagement, Peril = new PerilWatch(Vitals), WaitsAt = p => WaitsAt?.Invoke(p) == true };
            Shrines = new ShrineUser(Movement.Heart, Movement.Queries(Rules), Navigation, Navigation, Objects, Loot, reader, Clock, ShrineLines) { Engagement = engagement, Field = Rules.Field };
        }

        public Func<Point, bool>? WaitsAt { get; set; }

        public TellingReporter? Reporter { get; }

        public MoveWorld Movement { get; } = new() { Mode = 2 };

        public VitalsHistory Vitals { get; } = new();

        public FakeNavigation Navigation { get; } = new();

        public Rules Rules { get; } = new();

        public FakeClock Clock { get; } = new();

        public KeyInput Input { get; } = new();

        public TravelerTests.Portals Portals { get; } = new();

        public Scene Scene { get; }

        public LogLines<ObjectInteractor> ObjectLines { get; } = new();

        public LogLines<NpcInteractor> NpcLines { get; } = new();

        public LogLines<TownTripCheck> TripLines { get; } = new();

        public LogLines<LootCollector> LootLines { get; } = new();

        public LogLines<ShrineUser> ShrineLines { get; } = new();

        public ObjectInteractor Objects { get; }

        public NpcInteractor Npcs { get; }

        public Cinematics Cinematics { get; }

        public TownTripCheck Trips { get; }

        public LootCollector Loot { get; }

        public ShrineUser Shrines { get; }
    }

    /// <summary>The game as the interaction reads it: them (the movement fake's), objects, monsters, the inventory and the menus.</summary>
    private sealed class Scene(MoveWorld movement) : IGameReadSource
    {
        public List<GameObject> Objects { get; } = [];

        public List<Monster> Monsters { get; } = [];

        public Inventory Inventory { get; set; } = new();

        public OpenMenus Menus { get; set; }

        public HashSet<string> Panels { get; } = [];

        public Dictionary<QuestId, QuestStatus> Quests { get; } = [];

        public GameReader Reader => new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => movement.Player(),
            "Hover" => null,
            "Menus" => Menus,
            "Widgets" => Panels.ToDictionary(p => p, p => new Widget(p, IsActive: true, IsVisible: true)),
            "Objects" => (object)Objects.ToList(),
            "Monsters" => Monsters.ToList(),
            "Inventory" => Inventory,
            "Quests" => new Dictionary<QuestId, QuestStatus>(Quests),
            "IsInGame" or "PlayerInWorld" => true,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    /// <summary>
    /// What the interaction asks of the other roles, set by the test and recorded. Stage 69 (step 13): the ILegacyInteraction
    /// seam is retired, and this fake of it became fakes of the roles they take instead: the gear rules (what is worth
    /// picking up, what is worn: <see cref="IItemEvaluator"/>), the belt's layout (<see cref="IRestockPlan"/>), the room
    /// made (<see cref="MakeRoom"/>), the immunities (the monster reads' <see cref="IHurtCheck"/>), the selling visit
    /// (sent as <see cref="VisitTown"/>), the repairs' gold (<see cref="IRepairBudget"/>) and the no-potion rule (a real
    /// <see cref="FieldMode"/>). Each call noted in <see cref="Calls"/> as before.
    /// </summary>
    private sealed class Rules : IItemEvaluator, IRestockPlan, IHurtCheck, IRepairBudget
    {
        public List<string> Calls { get; } = [];

        public Func<Item, MainPlayer, IReadOnlyList<Item>, int, Monster?, IReadOnlyList<Item>, bool> Worth { get; set; } = (_, _, _, _, _, _) => true;

        public bool Wearable { get; set; } = true;

        public IReadOnlyList<PotionType> Layout { get; set; } = [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana];

        /// <summary>The field's mode the pick-up and the town trips read.</summary>
        public FieldMode Field { get; } = new();

        public bool NoPotions
        {
            get => Field.NoPotions;
            set => Field.NoPotions = value;
        }

        public bool Immune { get; set; }

        public bool Affordable { get; set; } = true;

        public Action? OnSellingVisit { get; set; }

        /// <summary>The pick-up's policy over these rules, as the bot builds it.</summary>
        public DefaultPickupPolicy Policy() => new(this, this, Field);

        // ---- IItemEvaluator (the pick-up asks what is worth it and what is worn) ----

        public bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold, Monster? mercenary = null,
            IReadOnlyList<Item>? mercenaryWears = null) =>
            Worth(item, player, equipped, totalGold, mercenary, mercenaryWears ?? []);

        public GearSlot SlotOf(Item item) => Wearable ? GearSlot.Torso : GearSlot.None;

        public bool CanWear(MainPlayer player, Item item) => throw new InvalidOperationException("Not asked by the pick-up.");

        public double? Score(Item item, CharacterClass characterClass) => throw new InvalidOperationException("Not asked by the pick-up.");

        public double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped) => throw new InvalidOperationException("Not asked by the pick-up.");

        public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1) =>
            throw new InvalidOperationException("Not asked by the pick-up.");

        // ---- IRestockPlan (the pick-up asks the belt's layout) ----

        public PotionType[] BeltLayout() => [.. Layout];

        public int SpareHealing => throw new InvalidOperationException("Not asked by the pick-up.");

        public int SpareMana => throw new InvalidOperationException("Not asked by the pick-up.");

        public int MinimumSpareMana => throw new InvalidOperationException("Not asked by the pick-up.");

        public int MinKeys => throw new InvalidOperationException("Not asked by the pick-up.");

        public int Rejuvenations => throw new InvalidOperationException("Not asked by the pick-up.");

        public bool UsesMana(CharacterClass characterClass) => throw new InvalidOperationException("Not asked by the pick-up.");

        public (int Belt, int Spare) PotionsWanted() => throw new InvalidOperationException("Not asked by the pick-up.");

        public bool ManaMissing() => throw new InvalidOperationException("Not asked by the pick-up.");

        public int Antidotes() => throw new InvalidOperationException("Not asked by the pick-up.");

        public int Thawings() => throw new InvalidOperationException("Not asked by the pick-up.");

        public Item? Surplus(Belt belt, PotionType type) => throw new InvalidOperationException("Not asked by the pick-up.");

        public int RejuvenationsCarried() => throw new InvalidOperationException("Not asked by the pick-up.");

        public bool WantsCubeRejuvenation(bool toBuy = true) => throw new InvalidOperationException("Not asked by the pick-up.");

        // ---- MakeRoom (the room made for a quest item) ----

        public Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, CancellationToken cancellationToken = default)
        {
            Calls.Add($"make room {width}x{height}{(dropKept ? " (kept too)" : "")}");
            return Task.CompletedTask;
        }

        // ---- ParkInStash (what the bag carries lent to the stash) ----

        /// <summary>Whether what is carried may be parked for a find.</summary>
        public bool Parks { get; set; }

        public Task<bool> ParkForAsync(IReadOnlyList<Item> incoming, IReadOnlySet<UnitId> keep, CancellationToken cancellationToken = default)
        {
            Calls.Add($"park for {incoming.Single().Class}");
            return Task.FromResult(Parks);
        }

        // ---- IHurtCheck (the monster reads' immunities) ----

        public bool CanHurt(MainPlayer player, Monster monster) => !Immune;

        // ---- VisitTown (the selling visit) ----

        public bool PotionsOnly { get; set; }

        public int Healed { get; private set; }

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default)
        {
            Healed++;
            return Task.CompletedTask;
        }

        public Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default)
        {
            Assert.Same(PotionsOnly ? TownVisitProfile.Quick : TownVisitProfile.Selling, profile);
            Calls.Add("selling visit");
            OnSellingVisit?.Invoke();
            return Task.CompletedTask;
        }

        // ---- IRepairBudget ----

        public bool RepairsAffordable() => Affordable;
    }

    /// <summary>The keys and clicks sent; <see cref="OnKey"/> and <see cref="OnLeftClick"/> act as the game would.</summary>
    private sealed class KeyInput : IGameInput, IButtonHold
    {
        /// <summary>Stands among the keys for the left mouse button held.</summary>
        public const int LeftHeld = 1;

        public void HoldLeft(TimeSpan length) => Keys.Add(LeftHeld);

        /// <summary>How often what the game may take for held was let go of.</summary>
        public int LetGo { get; private set; }

        public void LetGoOfHeld() => LetGo++;

        public IDisposable HoldRight() => throw new NotSupportedException();

        public void FollowHeld() => throw new NotSupportedException();

        public List<int> Keys { get; } = [];

        public int LeftClicks { get; private set; }

        public Action<int>? OnKey { get; set; }

        public Action? OnLeftClick { get; set; }

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
            LeftClicks++;
            OnLeftClick?.Invoke();
        }

        public void RightClick()
        {
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void PressKey(int virtualKey)
        {
            Keys.Add(virtualKey);
            OnKey?.Invoke(virtualKey);
        }

        public void ShiftPressKey(int virtualKey) => PressKey(virtualKey);

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    /// <summary>The lines a part logs, in order.</summary>
    internal sealed class LogLines<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    private sealed class Caster : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => 0x74;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.Selected);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    // No game files but an objects table with the Arcane Sanctuary's portal (the object click asks a kind's selection box, and how it opens).
    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => path.EndsWith("objects.txt", StringComparison.OrdinalIgnoreCase);

        public byte[]? ReadFile(string path) => Exists(path) ? "*ID\tName\tSelectable0\tSelectable1\tSelectable2\n298\tportal\t1\t0\t1\n"u8.ToArray() : null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
