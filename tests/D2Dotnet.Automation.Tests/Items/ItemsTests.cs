using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// Stage 39 of docs/architecture.md: the items and the mercenary moved into the library (ItemRules as GearEvaluator,
/// GearStrengthGoal, KeepPolicy, SellPolicy and the stash's GearStashPolicy; Runewords as RunewordPlanner and
/// RunewordCrafter; TownChores' look over the shops and hunt for bases as BaseHunter, its mercenary as
/// MercenaryService). The golden <c>DecisionGoldenTests.ItemRules_decisions</c> and <c>Runewords_decisions</c> pin the
/// moved decisions over the recorded moments; these pin each piece on its own: what is kept and a supply, what gear is
/// for which slot (hers and the mercenary's), what the build weighs, the Strength a clear upgrade asks, a charm, a
/// runeword planned, the bases refused this game only (the behaviour commit), the sockets remembered, the mercenary's
/// kind and price, the shops' budget and vendors, and the seams.
/// </summary>
public sealed class ItemsTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    // ---- KeepPolicy ----

    [Fact]
    public void Tomes_keys_runes_gems_treasures_and_runewords_are_kept()
    {
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.TomeOfTownPortal)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.Key)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.TirRune)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.HoradricCube)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Unique }));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Set }));
        Assert.False(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Magic }));
        Assert.True(KeepPolicy.IsTreasure(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Unique }));
        Assert.True(KeepPolicy.IsRune(Plain(ItemId.ZodRune)));
        Assert.False(KeepPolicy.IsRune(Plain(ItemId.Key)));
    }

    [Fact]
    public void Gold_and_the_two_scrolls_are_supplies_and_a_scroll_goes_into_its_tome()
    {
        Assert.True(KeepPolicy.IsSupply(Plain(ItemId.Gold)));
        Assert.True(KeepPolicy.IsSupply(Plain(ItemId.ScrollOfTownPortal)));
        Assert.False(KeepPolicy.IsSupply(Plain(ItemId.Key)));
        Assert.Equal(ItemId.TomeOfIdentify, KeepPolicy.TomeOf(Plain(ItemId.ScrollOfIdentify)));
        Assert.Equal(ItemId.TomeOfTownPortal, KeepPolicy.TomeOf(Plain(ItemId.ScrollOfTownPortal)));
        Assert.Null(KeepPolicy.TomeOf(Plain(ItemId.Key)));
        var tome = Plain(ItemId.TomeOfTownPortal) with { Stats = new StatList([new Stat(StatId.Quantity, 12)]) };
        Assert.True(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfTownPortal), [tome], full: false));
        Assert.False(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfTownPortal), [tome], full: true));
        Assert.False(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfIdentify), [tome], full: false));
    }

    [Fact]
    public void An_item_with_no_durability_left_is_broken_and_one_that_never_wears_out_is_not()
    {
        Assert.True(KeepPolicy.IsBroken(Plain(ItemId.ShortSword) with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 20), new Stat(StatId.Durability, 0)]),
        }));
        Assert.False(KeepPolicy.IsBroken(Plain(ItemId.ShortSword) with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 20), new Stat(StatId.Durability, 3)]),
        }));
        Assert.False(KeepPolicy.IsBroken(Plain(ItemId.ShortSword)));
    }

    [Fact]
    public void The_SampleBot_s_ItemRules_forwards_to_the_keep_policy()
    {
        var unique = Plain(ItemId.ShortSword) with { Quality = ItemQuality.Unique };
        Assert.Equal(KeepPolicy.IsKept(unique), ItemRules.IsKept(unique));
        Assert.Equal(KeepPolicy.IsTreasure(unique), ItemRules.IsTreasure(unique));
        Assert.Equal(SellPolicy.SellingBelowGold, ItemRules.SellingBelowGold);
        Assert.Equal(GearEvaluator.GoldEnough, ItemRules.GoldEnough);
    }

    // ---- GearEvaluator ----

    [GoldenTheory]
    [InlineData("cap", GearSlot.Head)]
    [InlineData("rin", GearSlot.Ring)]
    [InlineData("amu", GearSlot.Neck)]
    [InlineData("lbl", GearSlot.Belt)]
    [InlineData("lsd", GearSlot.Weapon)]
    [InlineData("lrg", GearSlot.Shield)]
    [InlineData("hp1", GearSlot.None)]
    public void Each_kind_of_gear_has_its_slot(string code, GearSlot slot) => Assert.Equal(slot, Gear().SlotOf(Of(code)));

    [GoldenFact]
    public void The_mercenary_s_weapon_is_his_act_s_and_class_items_are_hers()
    {
        var gear = Gear();
        Assert.Equal(GearSlot.Weapon, gear.MercenarySlotOf(Of("pax"), MonsterId.Guard));
        Assert.Equal(GearSlot.None, gear.MercenarySlotOf(Of("pax"), MonsterId.Rogue2));
        Assert.Equal(GearSlot.Weapon, gear.MercenarySlotOf(Of("sbw"), MonsterId.Rogue2));
        Assert.Equal(GearSlot.Head, gear.MercenarySlotOf(Of("cap"), MonsterId.Guard));
        Assert.Equal(GearSlot.Shield, gear.MercenarySlotOf(Of("lrg"), MonsterId.IronWolf));
        Assert.Equal(GearSlot.None, gear.MercenarySlotOf(Of("lrg"), MonsterId.Guard));
    }

    [GoldenFact]
    public void She_wears_what_her_level_strength_and_dexterity_meet()
    {
        var gear = Gear();
        var shield = Of("lrg");
        var needs = shield.Info!.RequiredStrength;
        Assert.True(needs > 10);
        Assert.False(gear.CanWear(Her(CharacterClass.Sorceress, level: 30, strength: needs - 1), shield));
        Assert.True(gear.CanWear(Her(CharacterClass.Sorceress, level: 30, strength: needs), shield));
    }

    [GoldenFact]
    public void The_build_weighs_its_maxed_attacks_most_and_a_one_point_utility_least()
    {
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress
            ? [(SkillId.FireBall, 20), (SkillId.FireMastery, 20), (SkillId.Warmth, 1)]
            : null);
        var needs = gear.NeedsOf(CharacterClass.Sorceress);
        Assert.Equal(12, needs.Skills[SkillId.FireBall]);
        Assert.Equal(6, needs.Skills[SkillId.FireMastery]);
        Assert.Equal(1, needs.Skills[SkillId.Warmth]);
        Assert.True(needs.Caster);
        Assert.Equal(Element.Fire, needs.SpellElement);
        var barbarian = gear.NeedsOf(CharacterClass.Barbarian);
        Assert.Empty(barbarian.Skills);
        Assert.False(barbarian.Caster);
        Assert.Equal(3, barbarian.LifePerVitality);
    }

    [GoldenFact]
    public void Unidentified_magic_has_no_score_and_a_broken_item_scores_nothing()
    {
        var gear = Gear();
        Assert.Null(gear.Score(Of("cap") with { Quality = ItemQuality.Magic, IsIdentified = false }, CharacterClass.Sorceress));
        Assert.Equal(0, gear.Score(Of("cap") with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 12), new Stat(StatId.Durability, 0), new Stat(StatId.Defense, 5)]),
        }, CharacterClass.Sorceress));
    }

    [GoldenFact]
    public void Anything_she_can_wear_beats_an_empty_slot()
    {
        var gear = Gear();
        var her = Her(CharacterClass.Sorceress, level: 30, strength: 200);
        Assert.True(gear.IsUpgrade(Of("cap"), her, []));
        Assert.False(gear.IsUpgrade(Of("hp1"), her, []));
    }

    [GoldenFact]
    public void A_clear_upgrade_kept_out_by_strength_alone_is_the_strength_wanted_and_one_out_of_reach_is_not()
    {
        var gear = Gear();
        var plate = Of("plt");
        var needs = plate.Info!.RequiredStrength;
        var her = Her(CharacterClass.Sorceress, level: 40, strength: needs - 10);
        Assert.False(gear.CanWear(her, plate));
        Assert.True(gear.Gain(plate, her, []) >= 8, $"a {plate.Class} gains {gear.Gain(plate, her, [])} over no armour");
        Assert.False(gear.IsUpgrade(plate, her, []));
        Assert.Equal(needs, gear.StrengthWanted);
        Assert.Equal(needs, gear.Strength.StrengthWanted);

        var far = Gear();
        far.IsUpgrade(plate, Her(CharacterClass.Sorceress, level: 40, strength: needs - 41), []);
        Assert.Equal(0, far.StrengthWanted);
    }

    // ---- SellPolicy ----

    [GoldenFact]
    public void Keys_tomes_unidentified_magic_and_what_she_would_wear_are_not_sold()
    {
        var gear = Gear();
        var sell = new SellPolicy(Data, gear);
        var her = Her(CharacterClass.Sorceress, level: 30, strength: 200);
        Assert.False(sell.IsToSell(Carried(ItemId.Key), her, []));
        Assert.False(sell.IsToSell(Carried(ItemId.TomeOfIdentify), her, []));
        Assert.False(sell.IsToSell(Of("cap") with { Location = ItemLocation.Inventory, Quality = ItemQuality.Magic, IsIdentified = false }, her, []));
        // (Nothing worn on her head: a cap is worn, not sold.)
        Assert.False(sell.IsToSell(Of("cap") with { Location = ItemLocation.Inventory }, her, []));
        Assert.True(sell.IsCharm(Of("cm1")));
        Assert.False(sell.IsCharm(Of("cap")));
    }

    [GoldenFact]
    public async Task The_carried_gear_is_explained_once_a_game()
    {
        var sell = new SellPolicy(Data, Gear());
        Assert.True(sell.ExplainOnce(new UnitId(7)));
        Assert.False(sell.ExplainOnce(new UnitId(7)));
        await sell.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        Assert.True(sell.ExplainOnce(new UnitId(7)));
    }

    // ---- The stash's policy ----

    [GoldenFact]
    public void The_stash_asks_the_gear_rules()
    {
        var gear = Gear();
        var policy = new GearStashPolicy(gear, new SellPolicy(Data, gear));
        var unique = Of("cap") with { Quality = ItemQuality.Unique, IsIdentified = true };
        Assert.True(policy.IsTreasure(unique));
        Assert.Equal(GearSlot.Head, policy.SlotOf(unique));
        Assert.Equal(GearSlot.Head, policy.MercenarySlotOf(unique, MonsterId.Guard));
        Assert.Equal(gear.Score(unique, CharacterClass.Sorceress), policy.Score(unique, CharacterClass.Sorceress));
        Assert.Equal(gear.MercenaryScore(unique), policy.MercenaryScore(unique));
        Assert.True(policy.IsCharm(Of("cm1")));
    }

    // ---- RunewordPlanner ----

    [GoldenFact]
    public void A_fingerprint_leaves_out_the_sockets_and_the_durability()
    {
        var a = Of("lsd") with { Stats = new StatList([new Stat(StatId.NumSockets, 3), new Stat(StatId.Durability, 10)]) };
        var b = Of("lsd") with { Stats = new StatList([new Stat(StatId.NumSockets, 2), new Stat(StatId.Durability, 4)]) };
        Assert.Equal(RunewordPlanner.Fingerprint(a), RunewordPlanner.Fingerprint(b));
        Assert.NotEqual(RunewordPlanner.Fingerprint(a), RunewordPlanner.Fingerprint(a with { IsEthereal = true }));
    }

    [GoldenFact]
    public void A_planned_base_is_told_apart_from_one_in_the_game()
    {
        var kind = Data.FindItem("sst")!;
        var planned = RunewordPlanner.Planned(kind, 2);
        Assert.True(RunewordPlanner.IsPlanned(planned));
        Assert.Equal(2, planned.GetStat(StatId.NumSockets));
        Assert.False(RunewordPlanner.IsPlanned(Of("sst")));
    }

    [GoldenFact]
    public void Sockets_read_are_remembered_and_a_base_not_flagged_socketed_has_none()
    {
        var (planner, store, _) = Planner([]);
        var staff = Base("sst", 2);
        Assert.Equal(2, planner.Sockets(staff));
        Assert.True(store.TryGet(RunewordPlanner.Fingerprint(staff), out var kept));
        Assert.Equal(2, kept);
        // (Carried, the count does not always read: the remembered one.)
        Assert.Equal(2, planner.Sockets(staff with { Stats = new StatList([new Stat(StatId.Defense, staff.Info!.MaxDefense)]) }));
        Assert.Equal(0, planner.Sockets(Of("sst")));
    }

    [GoldenFact]
    public async Task Leaf_is_planned_in_a_two_socket_staff_with_Tir_and_Ral_and_a_refused_base_only_for_this_game()
    {
        var (planner, _, _) = Planner([Owned(ItemId.TirRune), Owned(ItemId.RalRune)]);
        var staff = Base("sst", 2);
        var plan = planner.BestFor(staff);
        Assert.NotNull(plan);
        Assert.Equal("Leaf", plan.Runeword.Name);
        Assert.False(plan.ForMercenary);
        Assert.True(plan.Gain > RunewordPlanner.WorthMaking);
        Assert.StartsWith("Leaf (Tir Ral) in a ", plan.ToString(), StringComparison.Ordinal);

        planner.Refuse(staff.Id);
        Assert.Null(planner.BestFor(staff));
        await planner.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        Assert.NotNull(planner.BestFor(staff));
    }

    [GoldenFact]
    public void Without_the_runes_nothing_is_planned()
    {
        var (planner, _, _) = Planner([Owned(ItemId.TirRune)]);
        Assert.Null(planner.BestFor(Base("sst", 2)));
        Assert.False(planner.IsWorthyBase(Base("sst", 2)));
    }

    // ---- MercenaryService ----

    [Theory]
    [InlineData(CharacterClass.Sorceress, MercenaryKind.Act2Defensive)]
    [InlineData(CharacterClass.Necromancer, MercenaryKind.Act2Defensive)]
    [InlineData(CharacterClass.Paladin, MercenaryKind.Act2Offensive)]
    [InlineData(CharacterClass.Amazon, MercenaryKind.Act2Offensive)]
    public void A_caster_takes_the_defensive_guard_and_the_others_the_offensive_one(CharacterClass characterClass, MercenaryKind kind) =>
        Assert.All(new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell },
            difficulty => Assert.Equal(kind, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default.For(characterClass).Mercenary.For(difficulty)));

    [Fact]
    public void The_guard_s_kind_is_read_from_the_auras_on_her()
    {
        var defiance = new MainPlayer { States = [StateId.Defiance] };
        var might = new MainPlayer { States = [StateId.Might] };
        Assert.True(MercenaryService.IsKind(defiance, MercenaryKind.Act2Defensive, Difficulty.Normal));
        Assert.False(MercenaryService.IsKind(might, MercenaryKind.Act2Defensive, Difficulty.Normal));
        // (Holy Freeze puts none on her: in Nightmare the defensive one is neither Might nor Thorns.)
        Assert.True(MercenaryService.IsKind(new MainPlayer(), MercenaryKind.Act2Defensive, Difficulty.Nightmare));
        Assert.False(MercenaryService.IsKind(might, MercenaryKind.Act2Defensive, Difficulty.Nightmare));
        Assert.True(MercenaryService.IsKind(might, MercenaryKind.Act2Offensive, Difficulty.Nightmare));
        Assert.True(MercenaryService.IsKind(new MainPlayer { States = [StateId.BlessedAim] }, MercenaryKind.Act2Offensive, Difficulty.Hell));
    }

    [Theory]
    [InlineData(35, 9_180)]
    [InlineData(36, 9_720)]
    [InlineData(38, 10_830)]
    [InlineData(55, 22_680)]
    [InlineData(90, 50_000)]
    public void The_resurrection_costs_at_most_the_game_s_price_at_her_level(int level, int gold) =>
        Assert.Equal(gold, MercenaryService.ResurrectionCostAtMost(level));

    [Fact]
    public void The_routine_s_state_is_the_mercenary_s()
    {
        MercenaryState state = new D2Dotnet.Automation.Activities.TownVisitState();
        Assert.Equal(DateTime.MaxValue, state.MercenaryBesideSince);
        Assert.Null(state.RightMercenaryKind);
        Assert.Null(state.MercenaryDead);
        Assert.True(typeof(IGameLifecycleHandler).IsAssignableFrom(typeof(MercenaryService)));
    }

    // ---- BaseHunter ----

    [Theory]
    [InlineData(10_000, 1_500)]
    [InlineData(100_000, 15_000)]
    [InlineData(1_000_000, 25_000)]
    public void A_look_over_the_shops_spends_15_percent_of_her_gold_at_most_25000(int gold, int budget)
    {
        Assert.Equal(budget, BaseHunter.ShopBudget(gold));
        Assert.Equal(budget, TownChores.ShopBudget(gold));
    }

    [Fact]
    public void The_gear_vendors_are_the_town_s_and_out_of_town_the_smith_and_the_potion_seller()
    {
        Assert.Equal([MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix], BaseHunter.GearVendorsIn(AreaId.LutGholein));
        Assert.Equal([MonsterId.Charsi, MonsterId.Akara], BaseHunter.GearVendorsIn(AreaId.RogueEncampment));
        Assert.Equal([MonsterId.Larzuk, MonsterId.Akara], BaseHunter.GearVendorsIn(AreaId.BloodMoor));
        Assert.Equal(BaseHunter.InspectFromGold, TownChores.InspectFromGold);
        Assert.Equal(BaseHunter.ShopGain, TownChores.ShopGain);
    }

    // ---- The seams ----

    [Fact]
    public void The_bot_lends_the_mercenary_and_the_base_hunt_what_has_not_moved_yet()
    {
        Assert.True(typeof(ILegacyMercenary).IsAssignableFrom(typeof(Bot)));
        Assert.Null(typeof(ILegacyTownServices).Assembly.GetType("D2Dotnet.Automation.Migration.ILegacyItems"));
    }

    // ---- Fixture ----

    private static GearEvaluator Gear() => new(Data, _ => null);

    private static Item Plain(ItemId id) => new() { Id = new UnitId(10), Class = id, Quality = ItemQuality.Normal, IsIdentified = true };

    private static Item Carried(ItemId id) => Plain(id) with { Info = Data.Items.Find(id), Location = ItemLocation.Inventory };

    private static Item Of(string code)
    {
        var info = Data.FindItem(code) ?? throw new InvalidOperationException($"No item {code}.");
        return new Item
        {
            Id = new UnitId(20), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true,
            Stats = new StatList([new Stat(StatId.Defense, info.MaxDefense)]),
        };
    }

    private static Item Base(string code, int sockets) => Of(code) with
    {
        Id = new UnitId(30), IsSocketed = true, Location = ItemLocation.Inventory,
        Stats = new StatList([new Stat(StatId.NumSockets, sockets), new Stat(StatId.Defense, Data.FindItem(code)!.MaxDefense)]),
    };

    private static Item Owned(ItemId rune) =>
        new() { Id = new UnitId(100 + (uint)rune), Class = rune, Info = Data.Items.Find(rune), Quality = ItemQuality.Normal, Location = ItemLocation.Stash };

    private static MainPlayer Her(CharacterClass characterClass, int level, int strength) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Her",
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 100)]),
    };

    private static (RunewordPlanner Planner, MemorySockets Store, ItemsGame Game) Planner(IReadOnlyList<Item> owned)
    {
        var game = new ItemsGame { Player = Her(CharacterClass.Sorceress, level: 30, strength: 100), Inventory = new Inventory { Items = owned } };
        var store = new MemorySockets();
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress ? [(SkillId.FireBall, 20), (SkillId.FireBolt, 20)] : null);
        return (new RunewordPlanner(game.Reader, Data, gear, store, new ItemsLegacy(game), TimeProvider.System), store, game);
    }

    /// <summary>Socket counts kept in memory.</summary>
    private sealed class MemorySockets : ISocketCountStore
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public bool TryGet(string fingerprint, out int sockets) => _counts.TryGetValue(fingerprint, out sockets);

        public void Set(string fingerprint, int sockets) => _counts[fingerprint] = sockets;
    }

    /// <summary>A game of settable parts: the player and the inventory; no monsters.</summary>
    private sealed class ItemsGame : IGameReadSource
    {
        public MainPlayer? Player { get; set; }

        public Inventory Inventory { get; set; } = new();

        public GameReader Reader { get; }

        public ItemsGame() =>
            Reader = new GameReader(new GameProcess(new NoMemory()), Data, default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "MainPlayer" => Player,
            "Inventory" => Inventory,
            "Monsters" => (object)new List<Monster>(),
            "IsInGame" or "PlayerInWorld" => Player is not null,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;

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

    /// <summary>The town services' seam over the fake game: the player; nothing else is asked by the planner.</summary>
    private sealed class ItemsLegacy(ItemsGame game) : ILegacyTownServices
    {
        public AreaId Town => AreaId.RogueEncampment;

        public bool NoPotions => false;

        public MainPlayer Player() => game.Player!;

        public bool HasItem(ItemId item) => false;

        public int KeysCarried() => 0;

        public int TownPortals() => 0;

        public Task CloseDialogAsync(CancellationToken cancellationToken = default)
        {
            CloseDialog();
            return Task.CompletedTask;
        }

        public void CloseDialog() => throw new InvalidOperationException("No dialog in this test.");

        public void ClosePanels() => throw new InvalidOperationException("No panels in this test.");

        public Task StowCursorAndClosePanelsAsync(GameUi ui, CancellationToken cancellationToken = default)
        {
            StowCursorAndClosePanels(ui);
            return Task.CompletedTask;
        }

        public void StowCursorAndClosePanels(GameUi ui) => throw new InvalidOperationException("No panels in this test.");

        public Task ClearCursorAsync(CancellationToken cancellationToken = default)
        {
            ClearCursor();
            return Task.CompletedTask;
        }

        public void ClearCursor() => throw new InvalidOperationException("No cursor in this test.");

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(UseObject(objectClass, until));
        }

        public bool UseObject(ObjectId objectClass, Func<bool> until) => false;

        public Task MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken = default)
        {
            MakeRoomFor(width, height, dropKept);
            return Task.CompletedTask;
        }

        public void MakeRoomFor(int width, int height, bool dropKept)
        {
        }

        public Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default)
        {
            PickUpNearby(range);
            return Task.CompletedTask;
        }

        public void PickUpNearby(int range)
        {
        }

        public void IgnoreItem(UnitId id)
        {
        }

        public double LowestDurability() => 1;

        public bool MercenaryDead() => false;

        public Task<int> SellLootToSmithAsync(GameUi ui, CancellationToken cancellationToken = default) => Task.FromResult(SellLootToSmith(ui));

        public int SellLootToSmith(GameUi ui) => 0;

        public void Failure(string message) => throw new InvalidOperationException(message);

        public void Proof(string moment)
        {
        }
    }
}
