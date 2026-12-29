using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// Purchases from a fake shop that sells as the game does: nothing for a click within half a second of the last purchase,
/// and a whole belt for a right click with Shift held.
/// </summary>
public sealed class PurchaseTests
{
    private const ItemId Healing = ItemId.GreaterHealingPotion, Mana = ItemId.GreaterManaPotion;

    private readonly PanelScene _scene = new();
    private readonly PurchasePace _pace = new();
    private DateTimeOffset _soldAt = DateTimeOffset.MinValue;
    private int _refused;

    // How many a click with Shift held sells.
    private int _fill = 8;

    public PurchaseTests()
    {
        _scene.Game.Inventory = new Inventory { Gold = 10_000, StashGold = [50_000], Items = [Good(1, Healing, 0), Good(2, Mana, 1)] };
        _scene.OnClick = (kind, click) =>
        {
            if (kind == nameof(IGameInput.LeftClick))
                return;
            if (_scene.Now - _soldAt < TimeSpan.FromMilliseconds(500))
            {
                _refused++;
                return;
            }

            _soldAt = _scene.Now;
            var many = kind == nameof(IGameInput.RightClickStandingStill) ? _fill : 1;
            _scene.Game.Inventory = _scene.Game.Inventory with { Gold = _scene.Game.Inventory.Gold - 500 * many };
        };
    }

    [Fact]
    public async Task The_first_of_the_next_kind_waits_until_the_game_sells_again_whichever_panel_asks()
    {
        Assert.Equal(2, await Shop().BuyAsync(Healing, 2, keepGold: 0));
        Assert.Equal(2, await Shop().BuyAsync(Mana, 2, keepGold: 0));
        Assert.Equal(0, _refused);
    }

    // (A scroll is in its tome before it is paid for: a healing potion was clicked for with the 16 gold it left, 1.5 s for
    // nothing, run3849 09:09:18, 22 December 2026.)
    [Fact]
    public async Task What_the_purchase_before_still_owes_is_not_spent_on_the_next_kind()
    {
        // (Potions by their type, so their price is known from the table.)
        _scene.Game.Inventory = new Inventory
        {
            Gold = 700, StashGold = [0],
            Items = [Good(1, Healing, 0) with { Info = Info(Healing, ItemTypeCode.HealingPotion) }, Good(2, Mana, 1) with { Info = Info(Mana, ItemTypeCode.ManaPotion) }],
        };
        var clicks = 0;
        _scene.OnClick = (kind, _) =>
        {
            if (kind == nameof(IGameInput.LeftClick))
                return;
            clicks++;
            var inventory = _scene.Game.Inventory;
            _scene.Game.Inventory = inventory with { Items = [.. inventory.Items, Good(10, Healing, 5) with { Location = ItemLocation.Inventory }] };
            var paidAt = _scene.Now.AddMilliseconds(100);
            _scene.Clock.OnWait = () =>
            {
                if (_scene.Now >= paidAt)
                    _scene.Game.Inventory = _scene.Game.Inventory with { Gold = 200 };
            };
        };
        Assert.Equal(1, await Shop().BuyAsync(Healing, 1, keepGold: 0));
        Assert.Equal(700, _scene.Game.Inventory.Gold); // (not paid for yet)
        Assert.Equal(0, await Shop().BuyAsync(Mana, 1, keepGold: 0));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public async Task One_click_fills_the_belt_and_none_is_bought_singly()
    {
        Assert.Equal(8, await Shop().BuyFillAsync(Mana, fills: 8, count: 8, keepGold: 3_000));
        Assert.Equal(1, _scene.Input.Kinds.Count(k => k == nameof(IGameInput.RightClickStandingStill)));
        Assert.DoesNotContain(nameof(IGameInput.RightClick), _scene.Input.Kinds);
        Assert.Equal(6_000, _scene.Game.Inventory.Gold);
    }

    [Fact]
    public async Task A_fill_that_brings_one_is_made_up_singly_and_not_tried_again()
    {
        _fill = 1;
        Assert.Equal(5, await Shop().BuyFillAsync(Mana, fills: 5, count: 5, keepGold: 0));
        Assert.Equal(5, await Shop().BuyFillAsync(Healing, fills: 5, count: 5, keepGold: 0));
        Assert.Equal(1, _scene.Input.Kinds.Count(k => k == nameof(IGameInput.RightClickStandingStill)));
        Assert.Equal(0, _refused);
    }

    // (A belt with room for one more potion, and every tome of scrolls bought one by one for the rest of the run: run4395 01:15:51, 29 December 2026.)
    [Fact]
    public async Task A_fill_that_brings_one_after_one_that_brought_more_is_no_reason_to_stop_filling()
    {
        Assert.Equal(5, await Shop().BuyFillAsync(Mana, fills: 5, count: 5, keepGold: 0));
        _fill = 1;
        Assert.Equal(5, await Shop().BuyFillAsync(Mana, fills: 5, count: 5, keepGold: 0));
        Assert.Equal(5, await Shop().BuyFillAsync(Healing, fills: 5, count: 5, keepGold: 0));
        Assert.Equal(3, _scene.Input.Kinds.Count(k => k == nameof(IGameInput.RightClickStandingStill)));
    }

    // (343 gold carried, the rest from the stash, read in between: taken for one potion, and no tome filled any more; run4462 21:40:03, 29 December 2026.)
    [Fact]
    public async Task A_fill_paid_from_the_stash_too_is_counted_once_all_of_it_is_paid()
    {
        _scene.Game.Inventory = _scene.Game.Inventory with { Gold = 343 };
        var clicks = 0;
        _scene.OnClick = (kind, _) =>
        {
            if (kind == nameof(IGameInput.LeftClick))
                return;
            clicks++;
            _scene.Game.Inventory = _scene.Game.Inventory with { Gold = 0 };
            var paidAt = _scene.Now.AddMilliseconds(250);
            _scene.Clock.OnWait = () =>
            {
                if (_scene.Now >= paidAt)
                    _scene.Game.Inventory = _scene.Game.Inventory with { StashGold = [50_343 - 2_000] };
            };
        };
        Assert.Equal(4, await Shop().BuyFillAsync(Mana, fills: 4, count: 4, keepGold: 0));
        Assert.Equal(1, clicks);
        Assert.True(_pace.FillsWork);
    }

    [Fact]
    public async Task No_fill_that_would_cost_the_gold_kept()
    {
        // 8 at 500 of 60,000, with 57,000 kept: singly, until it is reached.
        await Shop().BuyFillAsync(Mana, fills: 8, count: 8, keepGold: 57_000);
        Assert.DoesNotContain(nameof(IGameInput.RightClickStandingStill), _scene.Input.Kinds);
    }

    [Fact]
    public void A_fill_takes_the_kind_s_columns_and_the_empty_ones_meant_for_it()
    {
        PotionType[] layout = [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana];
        // Two healing columns of one, two mana columns of one and three, four rows.
        Assert.Equal((6, 4), Slots(layout, [(0, 1), (1, 1)], [(2, 1), (3, 3)]));
        // A mana column empty: it is mana's, and healing would go into it.
        Assert.Equal((0, 7), Slots(layout, [(0, 1), (1, 1)], [(2, 1)]));
        // Two empty, one for each.
        Assert.Equal((0, 0), Slots(layout, [(0, 1)], [(2, 1)]));
    }

    private static (int Healing, int Mana) Slots(PotionType[] layout, (int Column, int Count)[] healing, (int Column, int Count)[] mana)
    {
        IEnumerable<Item> Column((int Column, int Count) c, ItemId id, string type) =>
            Enumerable.Range(0, c.Count).Select(row => new Item { Class = id, Info = Info(id, type), Location = ItemLocation.Belt, Position = new Point(c.Column + 4 * row, 0) });
        var belt = new Belt
        {
            Equipped = ItemId.PlatedBelt,
            Items = [.. healing.SelectMany(c => Column(c, Healing, ItemTypeCode.HealingPotion)), .. mana.SelectMany(c => Column(c, Mana, ItemTypeCode.ManaPotion))],
        };
        return (BeltFill.Slots(belt, layout, PotionType.Healing), BeltFill.Slots(belt, layout, PotionType.Mana));
    }

    [Fact]
    public async Task The_shop_the_character_stands_in_is_not_opened_again_and_another_s_is_closed_before_the_character_walks_on()
    {
        var opener = new Opener(() => _scene.Game.Inventory = new Inventory());
        _scene.Game.Inventory = new Inventory { Items = [Good(1, Healing, 0)] };
        _scene.Game.Menus = new OpenMenus { NpcShop = true };
        _pace.OpenWith = MonsterId.Ormus;
        Assert.True(await Shop(opener).OpenTradeAsync(MonsterId.Ormus, () => false));
        Assert.Empty(opener.Told);
        await Assert.ThrowsAsync<TimeoutException>(() => Shop(opener).OpenTradeAsync(MonsterId.Hratli, () => false));
        Assert.Equal(["close", "open"], opener.Told);
    }

    [Fact]
    public async Task A_gamble_s_price_is_read_with_the_game_told_the_cursor_is_over_it()
    {
        // (run2782: the aim alone was kept for a click that never came; the game showed no tooltip, no gamble was bought.)
        var amulet = new Item { Id = new UnitId(9), Class = ItemId.Amulet, Info = Info(ItemId.Amulet, "amul"), Location = ItemLocation.Vendor, Position = new Point(9, 1), Quality = ItemQuality.LowQuality };
        _scene.Game.Inventory = _scene.Game.Inventory with { Items = [amulet] };
        _scene.Ui.AimLeftPanel(HdLayout.Default.VendorGrid.CentreOfCells((9, 1), 1, 1));
        var over = _scene.Input.Aim;
        var gamble = Shop(tooltip: () => _scene.Input.Hovered == over ? "Amulet\nCost: 1500" : null);
        Assert.True(await gamble.BuyThisAsync(amulet, atMost: 5_000));
    }

    private sealed class Opener(Action closed) : INpcDialogOpener
    {
        public List<string> Told { get; } = [];

        public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
        {
            Told.Add("open");
            throw new TimeoutException("No town to walk in.");
        }

        public Task CloseDialogAsync(CancellationToken cancellationToken = default)
        {
            Told.Add("close");
            closed();
            return Task.CompletedTask;
        }
    }

    private VendorPanel Shop(INpcDialogOpener? opener = null, Func<string?>? tooltip = null) => new(_scene.Game.Reader, _scene.Ui,
        new NpcDialog(_scene.Game.Reader, _scene.Input, () => _scene.Game.Player!, _scene.Clock, new D2Dotnet.Automation.Learned.LearnedClicks(),
            new Lazy<INpcDialogOpener>(() => opener ?? TestHost.Stand<INpcDialogOpener>()), TestHost.Stand<IScreenAim>()), _scene.Clock, HdLayout.Default)
    {
        Pace = _pace,
        ReadTooltip = tooltip ?? (() => $"{_scene.Now:O}\nCost: 500"),
    };

    private static Item Good(uint id, ItemId item, int x) =>
        new() { Id = new UnitId(id), Class = item, Info = Info(item, ""), Location = ItemLocation.Vendor, Position = new Point(x, 0), Page = 3 };

    // (Their cost in the item table: the shop here sells each at 500.)
    private static ItemInfo Info(ItemId id, string type) => new(id, ItemKind.Misc, id.ToString(), "", "", "", "", "", type, 1, 1, 0, 0) { Cost = 500 };
}
