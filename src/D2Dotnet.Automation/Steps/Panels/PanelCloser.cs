using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's Bot.ClosePanels (Bot.Core.cs) at stage 69 of the architecture's migration (step 2): the
// reader, input and clock given to it, the key the library's VirtualKeys.Escape (was Interop.VkEscape, the same 0x1B).
// The wait keeps its name, so the idle log reads as before. (GameUi.ClosePanelsAsync is another rule: one Escape for the
// character, skill tree or inventory panel, 200 ms.)

/// <summary>Closes the game's open panels with Escape.</summary>
public sealed class PanelCloser
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Closes panels read by <paramref name="reader"/>, with Escape through <paramref name="input"/>.</summary>
    /// <param name="reader">Reads which panels are open.</param>
    /// <param name="input">The Escapes.</param>
    /// <param name="clock">The wait after each Escape.</param>
    public PanelCloser(GameReader reader, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _input, _clock) = (reader, input, clock);
    }

    // (The reader the quest log's picture waits on.)
    internal GameReader Reader => _reader;

    /// <summary>
    /// Closes the open panels (inventory, stash, shop...) with Escape: a panel covers half the screen, where clicks to
    /// walk would land on it. Up to three Escapes while any panel is open, each followed by a wait until the open panels
    /// change (250 ms at most: a key the game did not take).
    /// </summary>
    public void ClosePanels()
    {
        for (var i = 0; i < 3 && _reader.ReadMenus() is { IsAnyPanelOpen: true } before; i++)
        {
            _input.PressKey(VirtualKeys.Escape);
            _clock.Poll(() => _reader.ReadMenus() != before, TimeSpan.FromMilliseconds(250), "ClosePanels");
        }
    }
}
