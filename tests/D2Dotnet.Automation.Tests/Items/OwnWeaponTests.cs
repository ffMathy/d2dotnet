using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// Their own weapon back after a quest's (Khalim's Will, the Hellforge Hammer). Run 2617: the clicks at the orb failed, the
/// weapon was forgotten all the same, a Cloudy Sphere picked up went into their empty hand, and the character walked the Durance of Hate
/// with it, their staff in the inventory, for two and a half minutes.
/// </summary>
public sealed class OwnWeaponTests
{
    [Theory]
    [InlineData(ItemId.KhalimsWill)]
    [InlineData(ItemId.HellforgeHammer)]
    public async Task A_weapon_not_worn_again_is_kept_in_mind_until_it_is(ItemId quests)
    {
        var (bot, _, equipment) = await WorldAsync(quests);
        bot.WeaponClicksFail = true;

        Assert.False(await equipment.PutBackAsync(quests));
        Assert.True(equipment.HasOldWeapon);

        bot.WeaponClicksFail = false;
        Assert.True(await equipment.PutBackAsync(quests));
        Assert.Equal(ItemId.GnarledStaff, bot.Worn());
        Assert.False(equipment.HasOldWeapon);
    }

    // (The named mace, "could not be collected" for nine seconds, run3884 00:11:08.)
    [Fact]
    public void A_name_or_more_sockets_on_the_item_show_the_givers_work_done()
    {
        var mace = new Item { Class = ItemId.Mace, Quality = ItemQuality.Unique };
        Item With(int sockets) => mace with { Stats = new StatList([new Stat(StatId.NumSockets, sockets)]) };
        Assert.True(QuestWeapons.WorkedOn(mace, mace with { IsPersonalized = true }));
        Assert.True(QuestWeapons.WorkedOn(mace, With(2)));
        Assert.False(QuestWeapons.WorkedOn(mace, mace));
        Assert.False(QuestWeapons.WorkedOn(With(2), With(2)));
        Assert.False(QuestWeapons.WorkedOn(mace with { IsPersonalized = true }, mace with { IsPersonalized = true }));
    }

    [Fact]
    public void Something_picked_up_into_their_empty_hand_does_not_stand_in_for_their_weapon()
    {
        var sphere = new Item { Id = new UnitId(20), Class = ItemId.CloudySphere, Location = ItemLocation.Equipped, Position = new Point(4, 0) };
        var staff = new Item { Id = new UnitId(9), Class = ItemId.GnarledStaff, Location = ItemLocation.Inventory };
        static GearSlot Weapon(Item item) => GearSlot.Weapon;

        Assert.True(QuestWeapons.NeedsOwnWeapon([sphere, staff], ItemId.KhalimsWill, Weapon, old: staff.Id));
        // Their own choice of the two (no quest took the staff off), or the staff gone: left as it is.
        Assert.False(QuestWeapons.NeedsOwnWeapon([sphere, staff], ItemId.KhalimsWill, Weapon));
        Assert.False(QuestWeapons.NeedsOwnWeapon([sphere], ItemId.KhalimsWill, Weapon, old: staff.Id));
    }

    [Fact]
    public async Task A_new_game_forgets_the_unit_id_but_not_that_a_weapon_of_theirs_is_owed()
    {
        var (bot, _, equipment) = await WorldAsync(ItemId.KhalimsWill);

        equipment.ForgetGame();

        // (The quest was left by leaving the game, the will still in their hand.)
        Assert.True(equipment.HasOldWeapon);
        Assert.True(await equipment.PutBackAsync());
        Assert.NotEqual("WearOldWeapon KhalimsWill 9", bot.Calls[^1]);
        Assert.False(equipment.HasOldWeapon);

        equipment.ForgetGame();
        Assert.False(equipment.HasOldWeapon); // (Nothing owed: nothing made up.)
    }

    [Theory]
    [InlineData(ItemId.KhalimsWill)]
    [InlineData(ItemId.HellforgeHammer)]
    public async Task The_town_visit_wears_the_weapon_remembered_after_either_quest(ItemId quests)
    {
        var (bot, services, _) = await WorldAsync(quests);
        bot.Carry(ItemId.ShortStaff, new UnitId(8));
        var tasks = Tasks(bot, services);
        var chore = tasks.All.Single(t => t.Name == TownTaskNames.WearOldWeapon);
        using var visit = tasks.Begin(Blank<GameUi>());

        Assert.True(chore.ShouldRun(null!, out _)); // (The orb not smashed, the forge not struck: in their hand all the same.)
        await chore.RunAsync(null!);

        Assert.Equal("WearOldWeapon KhalimsWill 9", bot.Calls.Last());
        Assert.Equal(ItemId.GnarledStaff, bot.Worn());
        Assert.False(chore.ShouldRun(null!, out var why));
        Assert.Equal("no weapon of theirs was taken off for a quest", why);
    }

    // (A charm held as the bot was started again: eleven belt keys pressed for nothing; run4410 07:03:22, 29 December 2026.)
    [Fact]
    public async Task What_is_held_is_put_back_before_the_first_task_of_a_town_visit()
    {
        var (bot, services, _) = await WorldAsync(ItemId.KhalimsWill);
        var tasks = Tasks(bot, services);
        var town = new Town();
        await VisitTownHandler.Handle(new VisitTown(new TownVisitProfile("test", [new(TownTaskNames.WearOldWeapon)])), tasks, new TownRoutine(tasks.All, town, new ActivityReporter()), Blank<GameUi>, bot, default);
        Assert.Equal("ClearCursor", bot.Calls[0]);
        Assert.Contains("WearOldWeapon KhalimsWill 9", bot.Calls);
        Assert.True(town.Ended);
    }

    private sealed class Town : IVisitedTown
    {
        public bool Ended { get; private set; }

        public bool InTown => true;

        public bool CorpseInTown => false;

        public Task EndVisitAsync(CancellationToken cancellationToken = default)
        {
            Ended = true;
            return Task.CompletedTask;
        }
    }

    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T)); // (Never asked: only the weapon's chore runs.)

    private static TownTasks Tasks(FakeQuestBot bot, QuestServices services) =>
        new(new TownTaskRoles(Blank<RepairService>(), Blank<MercenaryService>(), Blank<BaseHunter>(), Blank<IdentifyService>(), RecordingBus.Of(_ => null),
            Blank<CubeUpgrades>(), Blank<RunewordCrafter>(), Blank<RestockService>(), Blank<GoldService>(), Blank<CorpseRecovery>(), Blank<RunewordPlanner>(),
            Blank<Automation.Interaction.LootCollector>(), Blank<BeltRefiller>(), bot, services, Blank<GearWearer>(), Blank<GearShopper>(), Blank<InventoryPacker>(),
            Blank<BeltStocker>(), Blank<TownSeller>(), Blank<TownVisitEnds>()), new ActivityReporter(), new TownVisitState());

    private static async Task<(FakeQuestBot Bot, QuestServices Services, EquipmentService Equipment)> WorldAsync(ItemId inHand)
    {
        var bot = new FakeQuestBot(AreaId.Travincal);
        bot.Wear(new UnitId(9), ItemId.GnarledStaff);
        bot.Carry(inHand, new UnitId(10));
        var services = bot.Services(new ListLogger());
        await services.Equipment!.WieldAsync(inHand);
        bot.Calls.Clear();
        return (bot, services, services.Equipment);
    }
}
