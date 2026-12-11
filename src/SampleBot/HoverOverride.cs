using D2Dotnet.Game;

/// <summary>
/// Makes a unit the game's hovered unit, wherever the cursor is: its type and id written into the game's hovered-unit
/// record (a flag, the type at +4, the id at +8) again and again while it is held (the game picks the hovered unit from
/// the cursor every frame, so one write does not last). A click or cast then goes at the unit itself, as a click on it
/// would: no pixel has to fall inside its selection box. (Oblivion Knights, tall and thin, were often not under the
/// pixel the casts aimed at, and the casts went past them.)
/// </summary>
internal sealed class HoverOverride : IDisposable
{
    private readonly InputHook _hook;
    private readonly nuint _address;
    private readonly Thread _writer;
    private volatile byte[]? _record;
    private volatile bool _stopped;

    public HoverOverride(InputHook hook, nuint address)
    {
        _hook = hook;
        _address = address;
        _writer = new Thread(Write) { IsBackground = true, Name = "Hover override", Priority = ThreadPriority.AboveNormal };
        _writer.Start();
    }

    /// <summary>The unit held as hovered, until <see cref="Release"/> (or another is held).</summary>
    public void Hold(UnitType type, UnitId id)
    {
        var record = new byte[12];
        BitConverter.TryWriteBytes(record.AsSpan(0), (ushort)1);
        BitConverter.TryWriteBytes(record.AsSpan(4), (uint)type);
        BitConverter.TryWriteBytes(record.AsSpan(8), id.Value);
        var changed = _record is not { } old || !old.AsSpan().SequenceEqual(record);
        _record = record;
        // The game takes it on its next frame: a moment for the first write before a click.
        if (changed)
            Clock.Sleep(TimeSpan.FromMilliseconds(20), "HoverOverride.Hold");
    }

    /// <summary>The game picks the hovered unit from the cursor again.</summary>
    public void Release() => _record = null;

    /// <summary>A scope that holds the unit and releases it at its end.</summary>
    public IDisposable Holding(UnitType type, UnitId id)
    {
        Hold(type, id);
        return new Releaser(this);
    }

    private sealed class Releaser(HoverOverride owner) : IDisposable
    {
        public void Dispose() => owner.Release();
    }

    private void Write()
    {
        while (!_stopped)
        {
            if (_record is { } record)
            {
                try
                {
                    _hook.WriteGame(_address, record);
                }
                catch (InvalidOperationException)
                {
                    _record = null; // the game has closed
                }

                // About four writes a frame at 60 frames a second, without a busy core.
                Clock.Sleep(TimeSpan.FromMilliseconds(4), "HoverOverride.Write");
            }
            else
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(10), "HoverOverride.Write");
            }
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _writer.Join(500);
    }
}
