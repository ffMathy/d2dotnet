using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The panels over a fake game that answers each click: the window at the layout's own size (3840 by 2160), so a click's
/// place in the panel is a point of the layout again.
/// </summary>
internal sealed class PanelScene
{
    private static readonly int Top = (int)Math.Round(2160 * 0.397) - 651;

    public PanelScene()
    {
        Ui = new GameUi(Game.Reader, Game.Reader.Database, Input, new Window(), () => Game.Player!, () => new KeyBindings(), Clock, new Uncalibrated(), _ => { }, HdLayout.Default);
        Input.Clicked = (kind, at) => OnClick?.Invoke(kind, at.X < 3840 / 2 ? (true, (at.X - 236, at.Y - Top)) : (false, (at.X - (3840 - 1394), at.Y - Top)));
    }

    public FakeGame Game { get; } = new() { Player = FakeGame.Alive(AreaId.PandemoniumFortress) };

    public FakeClock Clock { get; } = new();

    public ClickInput Input { get; } = new();

    public GameUi Ui { get; }

    /// <summary>The game's answer to a click: its kind, and where in the left panel (or the right one).</summary>
    public Action<string, (bool Left, (int X, int Y) At)>? OnClick { get; set; }

    public DateTimeOffset Now => Clock.Time.GetUtcNow();

    /// <summary>Puts an item where <paramref name="change"/> has it.</summary>
    public void Change(UnitId id, Func<Item, Item> change) =>
        Game.Inventory = Game.Inventory with { Items = [.. Game.Inventory.Items.Select(i => i.Id == id ? change(i) : i)] };

    internal sealed class ClickInput : IGameInput
    {
        private (int X, int Y) _aim;

        public Action<string, (int X, int Y)> Clicked { get; set; } = (_, _) => { };

        public List<string> Kinds { get; } = [];

        public void AimAt((int X, int Y) screen) => _aim = screen;

        /// <summary>Where the next click or key aims.</summary>
        public (int X, int Y) Aim => _aim;

        public void LeftClick() => Click(nameof(LeftClick));

        public void RightClick() => Click(nameof(RightClick));

        public void ShiftLeftClick() => Click(nameof(ShiftLeftClick));

        public void RightClickStandingStill() => Click(nameof(RightClickStandingStill));

        public List<int> Keys { get; } = [];

        public void PressKey(int virtualKey) => Keys.Add(virtualKey);

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        /// <summary>Where the game was last told the cursor is (a peek, a click); null before any.</summary>
        public (int X, int Y)? Hovered { get; private set; }

        public T Peek<T>((int X, int Y) screen, Func<T> read)
        {
            Hovered = screen;
            return read();
        }

        private void Click(string kind)
        {
            Kinds.Add(kind);
            Hovered = _aim;
            Clicked(kind, _aim);
        }
    }

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);
    }

    private sealed class Uncalibrated : IUiCalibrationStore
    {
        public UiCalibration Load(int width, int height) => throw new IOException("None kept.");

        public void Save(int width, int height, UiCalibration calibration)
        {
        }
    }
}
