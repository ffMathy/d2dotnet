using System.Runtime.InteropServices;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The stub <see cref="UnseenFrames"/> puts before the game's <c>IDXGISwapChain::Present</c>, run in this process in
/// front of a function of the test's own.
/// </summary>
public sealed unsafe class UnseenFramesTests
{
    private static (nint This, uint Interval, uint Flags) _seen;

    [Fact]
    public void The_stub_passes_every_call_on_with_the_games_interval_until_one_is_put_in()
    {
        var process = InputHook.OpenForWriting(Environment.ProcessId);
        try
        {
            var page = UnseenFrames.Place(process, (nint)(delegate* unmanaged<nint, uint, uint, int>)&Present);
            var (stub, interval, calls) = UnseenFrames.Parts(page);
            var present = (delegate* unmanaged<nint, uint, uint, int>)stub;

            Assert.Equal(7, present(42, 1, 3));
            Assert.Equal((42, 1u, 3u), _seen);

            InputHook.Write(process, interval, BitConverter.GetBytes(0));
            Assert.Equal(7, present(43, 1, 5));
            Assert.Equal((43, 0u, 5u), _seen);

            InputHook.Write(process, interval, BitConverter.GetBytes(-1));
            present(44, 2, 0);
            Assert.Equal((44, 2u, 0u), _seen);
            Assert.Equal(3, *(long*)calls);
        }
        finally
        {
            InputHook.Close(process);
        }
    }

    [Fact]
    public void It_is_installed_once_in_a_process_and_found_again()
    {
        // (This process: its own dxgi; a swap chain's Present goes through the stub as the game's does.)
        long before;
        using (var first = UnseenFrames.Install(Environment.ProcessId))
        {
            Assert.NotNull(first);
            before = first.Frames;
        }

        using var second = UnseenFrames.Install(Environment.ProcessId);
        Assert.NotNull(second);
        Assert.Equal(before, second.Frames);
    }

    [UnmanagedCallersOnly]
    private static int Present(nint chain, uint interval, uint flags)
    {
        _seen = (chain, interval, flags);
        return 7;
    }
}
