using System.Text;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Steps;

// Inside the namespace, so the library's panels come before the SampleBot's forwarders of the same name (global::).
using D2Dotnet.Automation.Steps.Panels;

/// <summary>
/// Stage 21 of docs/architecture.md: the panels in <c>D2Dotnet.Automation.Steps.Panels</c>. The layout holds the numbers
/// the SampleBot's GameUi, InventoryPanel, StashPanel and TownChores held; the clicks land where they landed (the
/// left and right panels' anchors, the scale by the window's height when no calibration is kept, the kept one when it
/// is); the stash's slots parse from its layout file; the gold dialog presses and types what TownChores did, its
/// waits named by its caller; and the SampleBot keeps no GameUi of its own.
/// </summary>
public sealed partial class PanelsTests
{
    [Fact]
    public void The_layout_holds_the_numbers_the_SampleBot_held()
    {
        var layout = HdLayout.Default;
        // GameUi.cs:30-41.
        Assert.Equal((2160d, 3840d), (layout.ReferenceHeight, layout.ReferenceWidth));
        Assert.Equal((0d, 0.397), layout.LeftAnchor);
        Assert.Equal((1d, 0.397), layout.RightAnchor);
        Assert.Equal((236, -651), layout.LeftPanel);
        Assert.Equal((-1394, -651), layout.RightPanel);
        Assert.Equal(436, layout.StatButtonX);
        Assert.Equal(new[] { 381, 638, 895, 1056 }, layout.StatButtonY);
        Assert.Equal(new[] { 130, 428, 724 }, layout.SkillTabX);
        Assert.Equal((160, 294, 99), (layout.SkillTabY, layout.SkillTabWidth, layout.SkillTabHeight));
        Assert.Equal(new[] { 253, 515, 775 }, layout.SkillColumnX);
        Assert.Equal(new[] { 296, 478, 654, 834, 1014, 1190 }, layout.SkillRowY);
        Assert.Equal(new[] { (40, 40), (20, 20), (60, 60), (0, 0) }, layout.ButtonInsides);
        // InventoryPanel (TownChores.cs): the grid from (93, 897), cells of 98.
        Assert.Equal((93 + 49, 897 + 49), layout.InventoryGrid.CentreOfCells((0, 0), 1, 1));
        Assert.Equal((93 + 98 * 2 + 98, 897 + 98 + 147), layout.InventoryGrid.CentreOfCells((2, 1), 2, 3));
        // StashPanel.cs:12-13: the personal tab 10 by 10 from (89, 219), the tabs from (82, 146), 195 by 72.
        Assert.Equal((89 + 98 * 3 + 49, 219 + 98 * 9 + 49), layout.StashGrid.CentreOfCells((3, 9), 1, 1));
        Assert.Equal((10, 10), (layout.StashGrid.Columns, layout.StashGrid.Rows));
        Assert.Equal((82 + 97, 146 + 36), layout.StashTabs.CentreOf(StashPanel.PersonalTab));
        Assert.Equal((82 + 97 + 4 * 195, 146 + 36), layout.StashTabs.CentreOf(StashPanel.RunesTab));
        // TownChores.cs:23 and 475.
        Assert.Equal((459, 1377), layout.GoldButton);
        Assert.Equal((454, 1386), layout.WithdrawButton);
    }

    [Fact]
    public void The_SampleBot_s_forwarders_give_the_library_s_geometry()
    {
        Assert.Equal(HdLayout.Default.InventoryGrid.CentreOfCells((4, 2), 1, 1), global::InventoryPanel.CentreOfCells((4, 2), 1, 1));
        Assert.Equal((0, 0), global::InventoryPanel.FreePlace([], 2, 4));
        Assert.Equal((0, 0), global::StashPanel.FreePlace([], 2, 4));
        Assert.Equal(StashPanel.GemsTab, global::StashPanel.GemsTab);
    }

    [Fact]
    public void Without_a_kept_calibration_a_click_is_scaled_by_the_window_s_height()
    {
        var (ui, input, _) = Ui(new Area(100, 50, 1280, 720), new NoCalibration());
        ui.ClickLeftPanel((10, 20));
        ui.ClickRightPanel((30, 40), right: true);
        ui.ClickRightPanel((30, 40), shift: true);
        var s = 720 / 2160d;
        var left = ((int)Math.Round(100 + (236 + 10) * s), (int)Math.Round(50 + 720 * 0.397 + (-651 + 20) * s));
        var right = ((int)Math.Round(100 + 1280 + (-1394 + 30) * s), (int)Math.Round(50 + 720 * 0.397 + (-651 + 40) * s));
        Assert.Equal(
            new[] { ("LeftClick", left), ("RightClick", right), ("ShiftLeftClick", right) },
            input.Clicks);
    }

    [Fact]
    public void A_kept_calibration_s_scale_is_used_for_its_window_size()
    {
        // Scale index 1: the tighter side of a window narrower than 16:9 (here its width).
        var store = new KeptCalibration(new UiCalibration(1, 20, 20));
        var (ui, input, _) = Ui(new Area(0, 0, 1000, 1000), store);
        ui.ClickLeftPanel((0, 0));
        var s = Math.Min(1000 / 3840d, 1000 / 2160d);
        Assert.Equal(("LeftClick", ((int)Math.Round(236 * s), (int)Math.Round(1000 * 0.397 - 651 * s))), Assert.Single(input.Clicks));
        Assert.Equal((1000, 1000), store.Asked);
    }

    [Fact]
    public void The_gold_dialog_presses_and_types_as_the_town_chores_did()
    {
        var (ui, input, clock) = Ui(new Area(0, 0, 2160 * 16 / 9, 2160), new NoCalibration());
        var gold = new GoldDialog(ui, input, clock, HdLayout.Default);
        SyncBridge.Run(() => gold.OpenDepositAsync("TownChores.StashGold"));
        SyncBridge.Run(() => gold.TypeAmountAsync(12345, "TownChores.StashGold"));
        gold.Confirm();
        SyncBridge.Run(() => gold.OpenWithdrawAsync("TownChores.WithdrawGold"));
        gold.Confirm();

        // At the reference size, a click lands on the layout's own pixels.
        Assert.Equal(
            new[]
            {
                ("LeftClick", (3840 - 1394 + 459, (int)Math.Round(2160 * 0.397) - 651 + 1377)),
                ("LeftClick", (236 + 454, (int)Math.Round(2160 * 0.397) - 651 + 1386)),
            },
            input.Clicks);
        Assert.Equal(Enumerable.Repeat(VirtualKeys.Back, 8).Append(VirtualKeys.Return).Append(VirtualKeys.Return), input.Keys);
        Assert.Equal("12345", Assert.Single(input.Typed));
        Assert.Equal(
            new[] { ("TownChores.StashGold", 500), ("TownChores.StashGold", 200), ("TownChores.WithdrawGold", 500) },
            clock.Waits);
    }

    [Fact]
    public void A_stash_tab_is_clicked_at_its_centre_and_given_400_ms()
    {
        var (ui, input, clock) = Ui(new Area(0, 0, 3840, 2160), new NoCalibration());
        var stash = new StashPanel(ui, clock, StashLayout.Empty, HdLayout.Default);
        SyncBridge.Run(() => stash.ShowTabAsync(StashPanel.GemsTab));
        SyncBridge.Run(() => stash.ShowPersonalTabOnceOpenAsync());
        var y = (int)Math.Round(2160 * 0.397) - 651 + 146 + 36;
        Assert.Equal(new[] { ("LeftClick", (236 + 82 + 97 + 2 * 195, y)), ("LeftClick", (236 + 82 + 97, y)) }, input.Clicks);
        Assert.Equal(new[] { ("StashPanel.ShowTab", 400), ("StashPanel.Open", 400), ("StashPanel.Open", 300) }, clock.Waits);
        Assert.Equal((0, 0), stash.FreePlace([], 1, 1));
    }

    [Fact]
    public void The_stash_s_slots_are_read_from_its_layout_file()
    {
        const string json = """
            {
              // The controller-free HD layout: comments and trailing commas are allowed.
              "children": [
                { "type": "Panel", "children": [
                  { "type": "AdvancedStashSlotWidget", "fields": { "itemCode": "gsv", "rect": { "x": 100, "y": 200, "width": 80, "height": 60 } } },
                  { "type": "AdvancedStashSlotWidget", "fields": { "itemCode": "r01", "rect": { "x": 10, "y": 20, "width": 30, "height": 40 } } },
                  { "type": "AdvancedStashSlotWidget", "fields": { "itemCode": "gsv", "rect": { "x": 0, "y": 0, "width": 1, "height": 1 } } },
                ] },
              ],
            }
            """;
        var layout = StashLayout.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Equal(2, layout.Slots.Count);
        // The first slot of a code is kept.
        Assert.Equal((100, 200, 80, 60), layout.Slots["gsv"]);
        Assert.Equal((10, 20, 30, 40), layout.Slots["r01"]);
        Assert.Same(StashLayout.Empty, StashLayout.Parse(null));
        Assert.Empty(StashLayout.From(new NoFiles()).Slots);
    }

    [Fact]
    public void The_SampleBot_keeps_no_GameUi_of_its_own()
    {
        var sampleBot = typeof(Bot).Assembly;
        Assert.Null(sampleBot.GetType("GameUi"));
        Assert.Equal(typeof(GameUi), typeof(Bot).GetProperty(nameof(Bot.Ui))!.PropertyType);
        foreach (var type in new[] { typeof(GameUi), typeof(InventoryPanel), typeof(StashPanel), typeof(GoldDialog), typeof(HdLayout), typeof(StashLayout) })
        {
            Assert.Equal("D2Dotnet.Automation.Steps.Panels", type.Namespace);
            Assert.Equal("D2Dotnet.Automation", type.Assembly.GetName().Name);
        }
    }

    private static (GameUi Ui, PanelInput Input, WaitLog Clock) Ui(Area area, IUiCalibrationStore store)
    {
        var input = new PanelInput();
        var clock = new WaitLog();
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets));
        var ui = new GameUi(reader, new GameDatabase(new NoFiles()), input, area, () => throw new InvalidOperationException("No player read."),
            () => throw new InvalidOperationException("No keys read."), clock, store, message => throw new InvalidOperationException(message), HdLayout.Default);
        return (ui, input, clock);
    }

    private sealed class Area((int X, int Y, int Width, int Height) area) : IClientArea
    {
        public Area(int x, int y, int width, int height)
            : this((x, y, width, height))
        {
        }

        public (int X, int Y, int Width, int Height) ClientArea() => area;
    }

    private sealed class NoCalibration : IUiCalibrationStore
    {
        public UiCalibration Load(int width, int height) => throw new IOException("Not calibrated.");

        public void Save(int width, int height, UiCalibration calibration) => throw new InvalidOperationException("Nothing is calibrated here.");
    }

    private sealed class KeptCalibration(UiCalibration kept) : IUiCalibrationStore
    {
        public (int Width, int Height)? Asked { get; private set; }

        public UiCalibration Load(int width, int height)
        {
            Asked = (width, height);
            return kept;
        }

        public void Save(int width, int height, UiCalibration calibration) => throw new InvalidOperationException("Already calibrated.");
    }

    // The waits asked for, by name and milliseconds; each moves a fake time on.
    private sealed class WaitLog : IGameClock
    {
        private readonly FakeTimeProvider _time = new();

        public List<(string Why, int Milliseconds)> Waits { get; } = [];

        public TimeProvider Time => _time;

        public void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default)
        {
            Waits.Add((why, (int)duration.TotalMilliseconds));
            _time.Advance(duration);
        }

        public ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default)
        {
            Sleep(duration, why, cancellationToken);
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(done());

        public ClockWait? WaitOn(int managedThreadId) => null;
        public IDisposable BeatOn(IHeartbeat heartbeat) => new NoBeat();

        private sealed class NoBeat : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class PanelInput : IGameInput
    {
        private (int X, int Y) _aim;

        public List<(string Click, (int X, int Y) At)> Clicks { get; } = [];

        public List<int> Keys { get; } = [];

        public List<string> Typed { get; } = [];

        public void AimAt((int X, int Y) screen) => _aim = screen;

        public void LeftClick() => Clicks.Add((nameof(LeftClick), _aim));

        public void RightClick() => Clicks.Add((nameof(RightClick), _aim));

        public void ShiftLeftClick() => Clicks.Add((nameof(ShiftLeftClick), _aim));

        public void RightClickStandingStill() => Clicks.Add((nameof(RightClickStandingStill), _aim));

        public void PressKey(int virtualKey) => Keys.Add(virtualKey);

        public void ShiftPressKey(int virtualKey) => Keys.Add(-virtualKey);

        public void TypeText(string text) => Typed.Add(text);

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    // A process with nothing in it: nothing is read from it here.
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
