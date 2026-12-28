using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's HoverOverride.cs at stage 17 of the architecture's migration: renamed HoveredUnitOverride, public,
// the hook taken as IInputHook (what the input's Hook gave then) and the clock (the bot's static Clock) given to it;
// otherwise unchanged. At stage 19 it takes the hook's writer (IProcessMemoryWriter, the same write) instead of the hook.

/// <summary>
/// Makes a unit the game's hovered unit, wherever the cursor is: its type and id written into the game's hovered-unit
/// record (a flag, the type at +4, the id at +8) again and again while it is held (the game picks the hovered unit from
/// the cursor every frame, so one write does not last). A click or cast then goes at the unit itself, as a click on it
/// would: no pixel has to fall inside its selection box. (Oblivion Knights, tall and thin, were often not under the
/// pixel the casts aimed at, and the casts went past them.)
/// </summary>
public sealed class HoveredUnitOverride : IDisposable
{
    private readonly IProcessMemoryWriter _memory;
    private readonly IGameClock _clock;
    private readonly nuint _address;
    private readonly Thread _writer;
    private volatile byte[]? _record;
    private volatile bool _stopped;
    private int _none;

    // The hovered unit's record with none in it.
    private readonly byte[] _nothing = new byte[12];

    public HoveredUnitOverride(IProcessMemoryWriter memory, nuint address, IGameClock clock)
    {
        _memory = memory;
        _clock = clock;
        _address = address;
        _writer = new Thread(Write) { IsBackground = true, Name = "Hover override", Priority = ThreadPriority.AboveNormal };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(_writer.Start);
    }

    /// <summary>The unit held as hovered, until <see cref="Release"/> (or another is held).</summary>
    public void Hold(UnitType type, UnitId id)
    {
        var record = new byte[12];
        BitConverter.TryWriteBytes(record.AsSpan(0), (ushort)1);
        BitConverter.TryWriteBytes(record.AsSpan(4), (uint)type);
        BitConverter.TryWriteBytes(record.AsSpan(8), id.Value);
        Hold(record);
    }

    private void Hold(byte[] record)
    {
        var changed = _record is not { } old || !old.AsSpan().SequenceEqual(record);
        _record = record;
        // The game takes it on its next frame: a moment for the first write before a click.
        if (!changed)
            return;
        var held = false;
        try
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(20), "HoverOverride.Hold");
            held = true;
        }
        finally
        {
            // (A wait is a safe point: a death or a stop thrown here left the dead monster's id written on, through the new
            // game's walks, as the caller had no scope yet to release.)
            if (!held)
                Release();
        }
    }

    /// <summary>The game picks the hovered unit from the cursor again.</summary>
    public void Release() => _record = null;

    /// <summary>A scope that holds the unit and releases it at its end.</summary>
    public IDisposable Holding(UnitType type, UnitId id)
    {
        Hold(type, id);
        return new Releaser(this);
    }

    /// <summary>A scope in which no unit is hovered (the record's flag off), whatever is under the cursor or held already (held again at its end): a cast goes at the ground there.</summary>
    public IDisposable HoldingNone()
    {
        Interlocked.Increment(ref _none);
        var none = new NoneReleaser(this);
        var held = false;
        try
        {
            _clock.Sleep(TimeSpan.FromMilliseconds(20), "HoverOverride.Hold");
            held = true;
        }
        finally
        {
            if (!held)
                none.Dispose();
        }

        return none;
    }

    /// <summary>True while a unit is held as hovered, written yet or not.</summary>
    public bool Holds => _record is not null;

    /// <summary>True inside a <see cref="HoldingNone"/>: whoever else writes the record writes nothing hovered too.</summary>
    public bool HoldsNone => Volatile.Read(ref _none) > 0;

    private sealed class NoneReleaser(HoveredUnitOverride owner) : IDisposable
    {
        private int _over;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _over, 1) == 0)
                Interlocked.Decrement(ref owner._none);
        }
    }

    private sealed class Releaser(HoveredUnitOverride owner) : IDisposable
    {
        public void Dispose() => owner.Release();
    }

    private void Write()
    {
        while (!_stopped)
        {
            if ((HoldsNone ? _nothing : _record) is { } record)
            {
                try
                {
                    _memory.Write(_address, record);
                }
                catch (InvalidOperationException)
                {
                    _record = null; // the game has closed
                }

                // About four writes a frame at 60 frames a second, without a busy core.
                _clock.Sleep(TimeSpan.FromMilliseconds(4), "HoverOverride.Write");
            }
            else
            {
                _clock.Sleep(TimeSpan.FromMilliseconds(10), "HoverOverride.Write");
            }
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _writer.Join(500);
    }
}
