using System.Collections.Immutable;
using D2Dotnet.Automation.Windows;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>The keys that tell the bot something (<see cref="IHotkey"/>), what each does and whether what it switches is on.</summary>
public sealed class Hotkeys : IOverlayContributor
{
    private readonly ImmutableArray<IHotkey> _keys;

    /// <summary>The card of <paramref name="keys"/>, in their order.</summary>
    public Hotkeys(IEnumerable<IHotkey> keys) => _keys = [.. keys];

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.Hotkeys = [.. _keys.Select(k => new HotkeyLine(k.Key, k.Does, k.IsOn))];
    }
}
