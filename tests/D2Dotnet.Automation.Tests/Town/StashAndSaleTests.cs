using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>
/// What a town visit does with the gear she carries, over a stash and an inventory that answer the clicks as the game's
/// do: an item picked up from the cell clicked, and put down on it. A broken item she would wear again once repaired is
/// neither sold nor stashed, and the shared tab's pages are filled before a treasure is sold.
/// </summary>
public sealed class StashAndSaleTests
{
    private static readonly UnitId CarriedItem = new(7);

    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public async Task A_broken_runeword_worth_repairing_is_not_sold()
    {
        // (A selling visit has no repair in it, and the repairs of a full one may lack the gold: the sale finds it broken.)
        var hisHelm = Worn("crn") with { Id = new UnitId(10), Location = ItemLocation.Mercenary };
        var bank = new Bank(Broken("hlm") with { IsRuneword = true }, Worn("skp"), hisHelm) { WithMercenary = true };
        await bank.Get<TownSeller>().SellAsync(bank.Get<GameUi>());
        Assert.Equal(0, bank.DialogsAsked);

        // One no better repaired than what she wears is of no use: sold, as before.
        var worse = new Bank(Broken("skp") with { IsRuneword = true }, Worn("crn", 100), hisHelm) { WithMercenary = true };
        await worse.Get<TownSeller>().SellAsync(worse.Get<GameUi>());
        Assert.NotEqual(0, worse.DialogsAsked);
    }

    [GoldenFact]
    public async Task A_weapon_and_a_shield_to_be_worn_together_are_not_sold_and_the_shield_alone_is()
    {
        Item Made(string runeword, string code, uint id, GemSlot slot, int sockets) => Data.RunewordCatalog.Simulate(
            Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) with { Id = new UnitId(id) };
        var staff = Made("Leaf", "cst", 20, GemSlot.Weapon, 2) with { Location = ItemLocation.Equipped };
        var shield = Made("Ancients' Pledge", "lrg", 21, GemSlot.Shield, 3) with { Location = ItemLocation.Inventory, Position = new Point(0, 0) };
        var sword = Of("bsd", 22, new Stat(StatId.AllSkills, 1)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(3, 0) };
        var both = new Bank(staff, shield, sword) { WithMercenary = true };
        await both.Get<TownSeller>().SellAsync(both.Get<GameUi>());
        Assert.Equal(0, both.DialogsAsked);

        var alone = new Bank(staff, shield) { WithMercenary = true };
        await alone.Get<TownSeller>().SellAsync(alone.Get<GameUi>());
        Assert.NotEqual(0, alone.DialogsAsked);
    }

    [GoldenFact]
    public async Task A_broken_treasure_worth_repairing_is_carried_to_the_smith_not_stashed_or_sold()
    {
        var bank = new Bank([Broken("hlm") with { Quality = ItemQuality.Set }, Worn("skp"), .. Full(ItemLocation.Stash, 0)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
        Assert.Empty(bank.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task With_the_personal_tab_full_a_treasure_goes_on_the_first_shared_page_with_room_and_comes_back_when_of_use()
    {
        var bank = new Bank([Idle("hlm"), Worn("crn"), .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.SharedStash, bank.Where(CarriedItem));
        Assert.Equal(2, bank.Game.Inventory.Items.Single(i => i.Id == CarriedItem).Page);
        Assert.Empty(bank.Get<StashService>().ToSell);

        // Her crown gone, the helm is of use: taken from its page.
        bank.Game.Inventory = new Inventory { Items = [.. bank.Game.Inventory.Items.Where(i => i.Location != ItemLocation.Equipped)] };
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
    }

    [GoldenFact]
    public async Task With_every_page_full_a_broken_treasure_is_judged_as_the_smith_gives_it_back()
    {
        // Broken, and not worth wearing over the crown: repaired worth more than the caps in the stash, one of which goes.
        var bank = new Bank([Broken("hlm") with { Quality = ItemQuality.Unique }, Worn("crn", 500), .. Full(ItemLocation.Stash, 0),
            .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));
        var sold = Assert.Single(bank.Get<StashService>().ToSell);
        Assert.NotEqual(CarriedItem, sold);
    }

    /// <summary>Her Leaf staff, off for a dagger and a shield, was sold at the same visit (14 December 2026, run 2684).</summary>
    [GoldenFact]
    public async Task The_staff_she_has_just_replaced_is_stashed_not_sold_and_comes_back_when_better()
    {
        var hisHelm = Worn("crn") with { Id = new UnitId(10), Location = ItemLocation.Mercenary };
        var (staff, dagger) = (Staff(), Dagger(skills: 4));
        var bank = new Bank(staff, dagger, hisHelm) { WithMercenary = true };
        bank.Get<FormerGear>().Replaced([staff], dagger);
        await bank.Get<TownSeller>().SellAsync(bank.Get<GameUi>());
        Assert.Equal(0, bank.DialogsAsked);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));

        // (A bot started anew knows it by its file. The dagger worse than it was thought: the staff is taken out to be worn.)
        bank = new Bank(staff with { Id = new UnitId(70), Location = ItemLocation.Stash }, Dagger(skills: 0)) { Files = bank.Files };
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(new UnitId(70)));
        Assert.Empty(bank.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task What_she_wore_before_is_sold_two_levels_later_and_carried_on_while_the_stash_has_no_room()
    {
        var (staff, dagger) = (Staff(), Dagger(skills: 4));
        var bank = new Bank(staff with { Location = ItemLocation.Stash }, dagger);
        bank.Get<FormerGear>().Replaced([staff], dagger);
        bank.Level(59);
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));
        bank.Level(60);
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
        Assert.Equal([CarriedItem], bank.Get<StashService>().ToSell);

        var full = new Bank([staff, dagger, .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        full.Get<FormerGear>().Replaced([staff], dagger);
        await full.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Inventory, full.Where(CarriedItem));
        Assert.True(full.Get<FormerGear>().Holds(staff));
        Assert.Empty(full.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public void Only_one_former_weapon_is_kept_the_better()
    {
        var (staff, dagger) = (Staff(), Dagger(skills: 4));
        var former = new Bank(staff, dagger).Get<FormerGear>();
        var wand = Of("wnd", 30, new Stat(StatId.AllSkills, 1)) with { Quality = ItemQuality.Magic };
        former.Replaced([wand], dagger);
        Assert.True(former.Holds(wand));
        former.Replaced([staff], dagger);
        var better = Of("cst", 31, new Stat(StatId.AllSkills, 6)) with { Quality = ItemQuality.Magic };
        former.Replaced([better], dagger);
        Assert.True(former.Holds(better));
        Assert.Equal([staff], former.LetGo([staff, better]));
        // Worn again, it is former gear no more.
        former.Replaced([dagger], better);
        Assert.False(former.Holds(better));
    }

    /// <summary>Her two-handed Spirit made, two helms in the bag and no place for her shield: the game refused the swap (14 December 2026, 13:11:09).</summary>
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_bag_is_cleared_before_a_two_handed_sword_takes_off_her_weapon_and_her_shield(bool stashFull)
    {
        var sword = Of("clm", 80, new Stat(StatId.AllSkills, 8)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory };
        var shield = Of("lrg", 81, new Stat(StatId.Durability, 20), new Stat(StatId.MaxDurability, 20)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };
        var helms = Enumerable.Range(0, 8).Select(i => Of("skp", 90 + (uint)i) with { Quality = i < 4 ? ItemQuality.Normal : ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(1 + i / 2 * 2, i % 2 * 2) }).ToList();
        IEnumerable<Item> stash = stashFull ? [.. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)] : [];
        var bank = new Bank([sword, shield, Dagger(skills: 0), Worn("crn"), .. helms, .. stash]) { BagStaysOpen = true };
        bank.Game.Menus = new OpenMenus { Inventory = true };
        var before = bank.Game.Inventory.Items.Select(i => i.Id).ToHashSet();

        await bank.Get<GearWearer>().WearUpgradesAsync(bank.Get<GameUi>());

        Assert.Equal(stashFull ? ItemLocation.Inventory : ItemLocation.Equipped, bank.Where(sword.Id));
        Assert.Equal(stashFull ? ItemLocation.Equipped : ItemLocation.Inventory, bank.Where(shield.Id));
        // Nothing half done, dropped or left in hand; the loot was for the vendor before it was for the stash.
        Assert.Equal(before, bank.Game.Inventory.Items.Select(i => i.Id).ToHashSet());
        Assert.DoesNotContain(bank.Game.Inventory.Items, i => i.Location == ItemLocation.Cursor);
        Assert.True(bank.DialogsAsked > 0);
        Assert.Equal(!stashFull, bank.Get<FormerGear>().Holds(shield));
        Assert.Equal(0, bank.Refusals);
    }

    // ---- The items ----

    private static Item Staff() => Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == "Leaf"), RunewordPlanner.Planned(Data.FindItem("cst")!, 2), GemSlot.Weapon)
        with { Id = CarriedItem, Location = ItemLocation.Inventory, Position = new Point(0, 0) };

    private static Item Dagger(int skills) => Of("dir", 71, new Stat(StatId.AllSkills, skills)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };

    private static Item Of(string code, uint id, params Stat[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Stats = new StatList(stats) };
    }

    // (The game drops a durability of 0 from the stats: none read.)
    private static Item Broken(string code) => Of(code, CarriedItem.Value, new(StatId.MaxDurability, 24), new(StatId.Defense, 16), new(StatId.LightningResist, 30),
        new(StatId.AllSkills, 1)) with { IsBroken = true, Location = ItemLocation.Inventory };

    private static Item Idle(string code) => Of(code, CarriedItem.Value, new(StatId.Durability, 24), new(StatId.MaxDurability, 24), new(StatId.Defense, 16))
        with { Quality = ItemQuality.Unique, Location = ItemLocation.Inventory };

    // (Her old cap, or a crown of hers, better than any other here.)
    private static Item Worn(string code, int resist = 40) => Of(code, 8, new Stat(StatId.Durability, 11), new Stat(StatId.MaxDurability, 18), new Stat(StatId.Defense, 8),
        new Stat(StatId.LightningResist, code == "crn" ? resist : 0), new Stat(StatId.AllSkills, code == "crn" ? 3 : 0)) with { Location = ItemLocation.Equipped };

    // Twenty-five unique caps of 2 by 2, all 100 cells.
    private static IEnumerable<Item> Full(ItemLocation location, byte page) => Enumerable.Range(0, 25).Select(i =>
        Of("cap", 1000 + (uint)page * 100 + (uint)i, new(StatId.Durability, 12), new(StatId.MaxDurability, 12), new(StatId.Defense, 3))
            with { Quality = ItemQuality.Unique, Location = location, Page = page, Position = new Point(i % 5 * 2, i / 5 * 2) });

    /// <summary>The town over a fake game: the stash opens at once, and the clicks on the two grids move the items.</summary>
    private sealed class Bank : IGameInput, IClientArea, IObjectUse, INpcDialogOpener, IUiCalibrationStore, IActMap
    {
        private static readonly HdLayout Layout = HdLayout.Default;
        private readonly ServiceProvider _provider;
        private (int X, int Y) _aim;
        private (int Tab, int Page) _shown;

        public Bank(params Item[] items)
        {
            Game.Player = new MainPlayer
            {
                Class = CharacterClass.Sorceress, Area = AreaId.RogueEncampment, IsMainPlayer = true, Name = "Her",
                BaseStats = new StatList([new Stat(StatId.Level, 58), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 100)]),
            };
            Game.Inventory = new Inventory { Items = items };
            _provider = TestHost.Over(Game, services => services.AddSingleton(Data).AddSingleton<IGameClock>(new FakeClock()).AddSingleton<IGameInput>(this)
                .AddSingleton<IClientArea>(this).AddSingleton<IObjectUse>(this).AddSingleton<INpcDialogOpener>(this).AddSingleton<IUiCalibrationStore>(this)
                .AddSingleton<IActMap>(this).AddSingleton(_ => new DataFolder(Files)));
        }

        // (What is kept of her across runs: each bank's own.)
        public string Files { get; init; } = Directory.CreateTempSubdirectory("bank").FullName;

        public void Level(int level) => Game.Player = Game.Player! with { BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 100)]) };

        public FakeGame Game { get; } = new();

        public int DialogsAsked { get; private set; }

        public bool WithMercenary
        {
            init
            {
                if (value)
                    Game.Monsters.Add(new Monster { Id = new UnitId(9), Class = MonsterId.Rogue2, Stats = new StatList([new Stat(StatId.Life, 100)]) });
            }
        }

        public T Get<T>()
            where T : notnull => _provider.GetRequiredService<T>();

        public ItemLocation Where(UnitId id) => Game.Inventory.Items.Single(i => i.Id == id).Location;

        // ---- The screen: 3840 by 2160, so a click lands on the layout's own pixels. ----

        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);

        public void AimAt((int X, int Y) screen) => _aim = screen;

        public void LeftClick()
        {
            var y = _aim.Y - (int)Math.Round(2160 * Layout.LeftAnchor.Y);
            if (_aim.X < 1920)
                LeftPanel((_aim.X - Layout.LeftPanel.X, y - Layout.LeftPanel.Y));
            else
                Cell(Layout.InventoryGrid, (_aim.X - 3840 - Layout.RightPanel.X, y - Layout.RightPanel.Y), ItemLocation.Inventory, 0);
        }

        public void RightClick() => throw new InvalidOperationException("No right click is for these panels.");

        public void ShiftLeftClick() => throw new InvalidOperationException("No Shift click is for these panels.");

        public void RightClickStandingStill() => throw new InvalidOperationException("No cast is for these panels.");

        // (Closed: the stash. The bag stays open for the clicks of a swap, whose key no test's game reads.)
        public bool BagStaysOpen { get; init; }

        public void PressKey(int virtualKey) => Game.Menus = new OpenMenus { Inventory = BagStaysOpen };

        public void ShiftPressKey(int virtualKey) => throw new InvalidOperationException("No Shift key is for these panels.");

        public void TypeText(string text) => throw new InvalidOperationException("Nothing is typed here.");

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(ObjectId.Bank, objectClass);
            Game.Menus = Game.Menus with { Stash = true, Inventory = true };
            return Task.FromResult(until?.Invoke() ?? true);
        }

        // (No NPC answers: what is asked is seen by the asking.)
        public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
        {
            DialogsAsked++;
            return Task.FromResult(false);
        }

        public Task CloseDialogAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public UiCalibration Load(int width, int height) => throw new IOException("Not calibrated.");

        public void Save(int width, int height, UiCalibration calibration)
        {
        }

        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = AreaId.RogueEncampment }] };

        public GeneratedAct? KnownAct => Act;

        private void LeftPanel((int X, int Y) at)
        {
            for (var tab = StashPanel.PersonalTab; tab <= StashPanel.RunesTab; tab++)
            {
                if (at == Layout.StashTabs.CentreOf(tab))
                    _shown = (tab, _shown.Page);
            }

            if (at == Layout.SharedPageLeft)
                _shown.Page = Math.Max(0, _shown.Page - 1);
            else if (at == Layout.SharedPageRight)
                _shown.Page = Math.Min(StashPanel.SharedPages - 1, _shown.Page + 1);
            else if (_shown.Tab == StashPanel.PersonalTab)
                Cell(Layout.StashGrid, at, ItemLocation.Stash, 0);
            else if (_shown.Tab == StashPanel.SharedTab)
                Cell(Layout.StashGrid, at, ItemLocation.SharedStash, (byte)(_shown.Page + 1));
        }

        public int Refusals { get; private set; }

        // A weapon held, clicked on her hand: the one there comes onto the cursor, and her shield into the bag for a two-handed
        // one; with no room for it there the game does nothing.
        private void Wear(Item held)
        {
            var items = Game.Inventory.Items;
            var shield = held.Info!.IsTwoHanded ? items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.Class == ItemId.LargeShield) : null;
            var place = shield is null ? null : InventoryPanel.FreePlace(items, 2, 3);
            if (shield is not null && place is null)
            {
                Refusals++;
                return;
            }

            Game.Inventory = new Inventory
            {
                Items = [.. items.Select(i => i.Id == held.Id ? i with { Location = ItemLocation.Equipped, Position = new Point(4, 0) }
                    : i.Id == shield?.Id ? i with { Location = ItemLocation.Inventory, Position = new Point(place!.Value.X, place.Value.Y) }
                    : i.Location == ItemLocation.Equipped && i.Class == ItemId.Dagger ? i with { Location = ItemLocation.Cursor } : i)],
            };
        }

        // A click on a grid: the item held put down with its middle there, else the one under the pointer picked up.
        private void Cell(PanelGrid grid, (int X, int Y) at, ItemLocation location, byte page)
        {
            var cells = (X: (double)(at.X - grid.X) / grid.Cell, Y: (double)(at.Y - grid.Y) / grid.Cell);
            var items = Game.Inventory.Items;
            if (cells.X < 0 || cells.Y < 0 || cells.X >= grid.Columns || cells.Y >= grid.Rows)
            {
                if (location == ItemLocation.Inventory && items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } worn)
                    Wear(worn);
                return;
            }

            Item moved, now;
            if (items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } held)
            {
                moved = held;
                now = held with
                {
                    Location = location, Page = page,
                    Position = new Point((int)Math.Round(cells.X - held.Info!.InventoryWidth / 2.0), (int)Math.Round(cells.Y - held.Info.InventoryHeight / 2.0)),
                };
            }
            else if (items.FirstOrDefault(i => i.Location == location && i.Page == page && i.Position.X <= cells.X && cells.X < i.Position.X + i.Info!.InventoryWidth
                         && i.Position.Y <= cells.Y && cells.Y < i.Position.Y + i.Info.InventoryHeight) is { } under)
                (moved, now) = (under, under with { Location = ItemLocation.Cursor });
            else
                return;
            Game.Inventory = new Inventory { Items = [.. items.Where(i => i.Id != moved.Id), now] };
        }
    }
}
