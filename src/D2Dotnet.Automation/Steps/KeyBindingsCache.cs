using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps;

// Moved verbatim from the SampleBot's Bot.Keys, _keys and RefreshKeys (Bot.Core.cs) at stage 69 (step 1) of
// .claude/rules/design.md.

/// <summary>The game's key bindings, read once and again after <see cref="Refresh"/> (after binding skills).</summary>
public sealed class KeyBindingsCache
{
    private readonly GameReader _reader;
    private KeyBindings? _keys;

    /// <summary>The bindings of <paramref name="reader"/>'s game.</summary>
    /// <param name="reader">Reads the game.</param>
    public KeyBindingsCache(GameReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>The key bindings, read once.</summary>
    public KeyBindings Keys => _keys ??= _reader.ReadKeyBindings();

    /// <summary>Reads the key bindings again (after binding skills).</summary>
    public void Refresh() => _keys = null;
}
