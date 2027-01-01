using System.Collections.Concurrent;

namespace D2Dotnet.Automation.Windows.Tests;

/// <summary>The key that keeps the computer and its screen awake, or lets them sleep.</summary>
public sealed class KeepAwakeTests
{
    private const uint Awake = Interop.EsContinuous | Interop.EsSystemRequired | Interop.EsDisplayRequired, Free = Interop.EsContinuous;

    // (What was asked of Windows, and by which thread: it forgets what a thread asked as that ends.)
    private readonly BlockingCollection<(uint Flags, int Thread)> _asked = [];
    private volatile bool _pressed;
    private int _looks;

    private KeepAwake Make(bool startsOn) => new(Look, flags => _asked.Add((flags, Environment.CurrentManagedThreadId)), startsOn);

    private bool Look()
    {
        Interlocked.Increment(ref _looks);
        return _pressed;
    }

    // Nothing more asked of Windows though the key was looked at several times since.
    private void NothingMore(string otherwise)
    {
        var from = Volatile.Read(ref _looks);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _looks) >= from + 3, TimeSpan.FromSeconds(10)), "The key is not looked at.");
        Assert.False(_asked.TryTake(out _), otherwise);
    }

    private (uint Flags, int Thread) Next()
    {
        Assert.True(_asked.TryTake(out var next, TimeSpan.FromSeconds(10)), "Nothing was asked of Windows.");
        return next;
    }

    [Fact]
    public void Each_press_switches_it_once_and_the_end_lets_all_sleep()
    {
        var keep = Make(startsOn: true);
        var (flags, thread) = Next();
        Assert.Equal(Awake, flags);
        Assert.True(keep.IsOn);

        _pressed = true;
        Assert.Equal((Free, thread), Next());
        Assert.False(keep.IsOn);
        NothingMore("Held down, it switched again.");

        _pressed = false;
        NothingMore("Let go, it switched.");
        _pressed = true;
        Assert.Equal((Awake, thread), Next());
        Assert.True(keep.IsOn);

        keep.Dispose();
        Assert.Equal((Free, thread), Next());
    }

    [Fact]
    public void Started_off_with_the_key_held_it_stays_off()
    {
        _pressed = true;
        using var keep = Make(startsOn: false);
        Assert.Equal(Free, Next().Flags);
        NothingMore("A key held since before counted as a press.");
        Assert.False(keep.IsOn);
    }
}
