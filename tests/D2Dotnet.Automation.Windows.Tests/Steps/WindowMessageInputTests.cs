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
        var seen = game.SeenOnce(5);
        Assert.Equal([(KeyDown, true), (MouseMove, true), (RightDown, true), (RightUp, true), (KeyUp, true)], seen.Select(s => (s.Message, s.Shift)));
        Assert.NotEqual(seen[1].Look, seen[2].Look); // the move in a look before the press: else the press does nothing
        Assert.Single(seen.Skip(2).Select(s => s.Look).Distinct());
        Assert.False(game.ShiftHeld);
    }

    [Fact]
    public void The_next_cast_at_the_same_spot_is_one_look()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.RightClick();
        game.SeenOnce(3);
        game.Clear();
        input.AimAtWorld((640, 300));
        input.RightClick();
        var seen = game.SeenOnce(3);
        Assert.Equal([MouseMove, RightDown, RightUp], seen.Select(s => s.Message));
        Assert.Single(seen.Select(s => s.Look).Distinct());
    }

    [Fact]
    public void A_click_on_a_button_rests_on_it_before_the_press()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.AimAt((640, 300));
        input.RightClick();
        var seen = game.SeenOnce(3);
        Assert.Equal([MouseMove, RightDown, RightUp], seen.Select(s => s.Message));
        Assert.NotEqual(seen[0].Look, seen[1].Look);
    }

    // (Held back for a burst, as a cast in the world is, the down and the up came together: no hold at all.)
    [Fact]
    public void A_key_held_after_an_aim_in_the_world_is_down_for_as_long_as_it_is_held()
    {
        using var game = new SlowWindow();
        var input = game.Input();
        input.AimAtWorld((640, 300));
        input.HoldKey(0x20, TimeSpan.FromMilliseconds(700));
        var seen = game.SeenOnce(3);
        Assert.Equal((KeyDown, KeyUp), (seen[0].Message, seen[^1].Message));
        Assert.True(seen[^1].Look > seen[0].Look);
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

        private readonly List<(int Message, bool Shift, int Look)> _seen = [];

        // What the window has taken, once it has taken so many or twenty seconds have gone. (The input waits a second for each
        // message; on a slow build server that ran out before the window's next look, and the list was read empty, 19
        // December 2026, run 50518831028. The window's thread writes it: read under its lock.)
        public List<(int Message, bool Shift, int Look)> SeenOnce(int count)
        {
            var deadline = Environment.TickCount64 + 20_000;
            while (true)
            {
                lock (_seen)
                    if (_seen.Count >= count || Environment.TickCount64 > deadline)
                        return [.. _seen];
                Thread.Sleep(10);
            }
        }

        public void Clear()
        {
            lock (_seen)
                _seen.Clear();
        }

        public bool ShiftHeld { get; private set; }

        public BlockedCalls Blocked => default;

        public void Aim((int X, int Y) screen)
        {
        }

        public void Shift(bool down) => ShiftHeld = down;

        public WindowMessageInput Input()
        {
            var clock = new GameClock();
            return new WindowMessageInput(GameWindow.FromHandle(Handle, clock), this, clock, new ActivityReporter(), new InputStats())
            {
                // (A build server stood still for more than the game's second, and the press was never sent: CI of e8f3bfd4, 25 December 2026.)
                TakenWithin = 20_000,
            };
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg is MouseMove or RightDown or RightUp or KeyDown or KeyUp)
                lock (_seen)
                    _seen.Add((m.Msg, ShiftHeld, _look));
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
