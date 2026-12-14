using System.Windows.Forms;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The messages <see cref="WindowMessageInput"/> sends, to a window that looks at its messages every 250 ms only, as the
/// game's does while nobody can see it (the session locked: measured 2026-12-14, a click took two or three such looks).
/// </summary>
public sealed class WindowMessageInputTests
{
    private const int MouseMove = 0x200, RightDown = 0x204, RightUp = 0x205, KeyDown = 0x100, KeyUp = 0x101;

    [Fact]
    public void A_cast_at_a_new_spot_is_two_looks_of_the_game_in_order_with_shift_held()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.RightClickStandingStill();
        Assert.Equal([(KeyDown, true), (MouseMove, true), (RightDown, true), (RightUp, true), (KeyUp, true)], game.Seen.Select(s => (s.Message, s.Shift)));
        Assert.NotEqual(game.Seen[1].Look, game.Seen[2].Look); // the move in a look before the press: else the press does nothing
        Assert.Single(game.Seen.Skip(2).Select(s => s.Look).Distinct());
        Assert.False(game.ShiftHeld);
    }

    [Fact]
    public void The_next_cast_at_the_same_spot_is_one_look()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.RightClick();
        game.Seen.Clear();
        input.AimAtWorld((640, 300));
        input.RightClick();
        Assert.Equal([MouseMove, RightDown, RightUp], game.Seen.Select(s => s.Message));
        Assert.Single(game.Seen.Select(s => s.Look).Distinct());
    }

    [Fact]
    public void A_click_on_a_button_rests_on_it_before_the_press()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.AimAt((640, 300));
        input.RightClick();
        Assert.Equal([MouseMove, RightDown, RightUp], game.Seen.Select(s => s.Message));
        Assert.NotEqual(game.Seen[0].Look, game.Seen[1].Look);
    }

    // A hidden window on a thread of its own, which looks at its messages every 250 ms.
    private sealed class SlowWindow : NativeWindow, IInputHook, IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _made = new();
        private volatile bool _done;
        private int _look;

        public SlowWindow()
        {
            _thread = new Thread(() =>
            {
                CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), Width = 1280, Height = 720, Caption = "slow game" });
                _made.Set();
                while (!_done)
                {
                    Thread.Sleep(250);
                    _look++;
                    Application.DoEvents();
                }

                DestroyHandle();
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _made.Wait();
        }

        public List<(int Message, bool Shift, int Look)> Seen { get; } = [];

        public bool ShiftHeld { get; private set; }

        public BlockedCalls Blocked => default;

        public void Aim((int X, int Y) screen)
        {
        }

        public void Shift(bool down) => ShiftHeld = down;

        public WindowMessageInput Input()
        {
            var clock = new GameClock();
            return new WindowMessageInput(GameWindow.FromHandle(Handle, clock), this, clock, new ActivityReporter(), new InputStats());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg is MouseMove or RightDown or RightUp or KeyDown or KeyUp)
                Seen.Add((m.Msg, ShiftHeld, _look));
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            _done = true;
            _thread.Join();
            _made.Dispose();
        }
    }
}
