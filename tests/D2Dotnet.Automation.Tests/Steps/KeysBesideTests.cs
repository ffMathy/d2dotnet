using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.Steps;

public sealed class KeysBesideTests
{
    [Fact]
    public async Task A_belt_key_goes_beside_a_send_that_holds_the_gate()
    {
        // (09:51, 17 December 2026: the survival watch's potions waited behind a cast's send that never ended, and the character died.)
        var inner = new Input();
        var input = new InstrumentedGameInput(inner, new GameStateGeneration());
        var cast = Task.Factory.StartNew(() => input.LeftClick(), TaskCreationOptions.LongRunning);
        Assert.True(inner.Clicking.Wait(TimeSpan.FromSeconds(5)));

        var drink = Task.Run(() => input.PressBeside(0x31));

        await drink.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([0x31], inner.Beside);
        Assert.False(cast.IsCompleted);
        inner.Release.Set();
        await cast.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void An_input_without_keys_beside_sends_it_as_any_key()
    {
        var keys = new List<int>();
        var input = new InstrumentedGameInput(new PlainInput(keys), new GameStateGeneration());

        input.PressBeside(0x32);

        Assert.Equal([0x32], keys);
    }

    private sealed class Input : IGameInput, IKeysBeside
    {
        public ManualResetEventSlim Clicking { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public List<int> Beside { get; } = [];

        public void AimAt((int X, int Y) screen)
        {
        }

        // A send that does not end until let go: the gate held all the while.
        public void LeftClick()
        {
            Clicking.Set();
            Release.Wait(TimeSpan.FromSeconds(30));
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
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();

        public void PressBeside(int virtualKey) => Beside.Add(virtualKey);
    }

    private sealed class PlainInput(List<int> keys) : IGameInput
    {
        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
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

        public void PressKey(int virtualKey) => keys.Add(virtualKey);

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }
}
