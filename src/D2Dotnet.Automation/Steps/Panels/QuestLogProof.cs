using D2Dotnet.Game;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Steps.Panels;

// Stage 69 (step 3) of the architecture's migration: the SampleBot's Bot.ProofQuestLog (Bot.Diagnostics.cs) moved here
// verbatim. It presses a key and waits, which the cross-cutting diagnostics may not (they use only L1), so it is a
// step over the panels, taking its pictures through the screenshots and the trail.

/// <summary>The quest log pictured: proof of a quest's state.</summary>
public sealed class QuestLogProof : IQuestLogProof
{
    private readonly PanelCloser _panels;
    private readonly IGameInput _input;
    private readonly KeyBindingsCache _keys;
    private readonly IGameClock _clock;
    private readonly IScreenshots _screenshots;
    private readonly ProofTrail _trail;

    /// <summary>The quest log opened with <paramref name="input"/>, pictured by <paramref name="trail"/> or <paramref name="screenshots"/>.</summary>
    /// <param name="panels">Closes the panels before and after.</param>
    /// <param name="input">Presses the quest log's key.</param>
    /// <param name="keys">The quest log's key.</param>
    /// <param name="clock">The wait for the panel to show.</param>
    /// <param name="screenshots">A plain screenshot, without a trail.</param>
    /// <param name="trail">A picture in the trail, when one runs.</param>
    public QuestLogProof(PanelCloser panels, IGameInput input, KeyBindingsCache keys, IGameClock clock, IScreenshots screenshots,
        ProofTrail trail)
    {
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(screenshots);
        ArgumentNullException.ThrowIfNull(trail);
        (_panels, _input, _keys, _clock, _screenshots, _trail) = (panels, input, keys, clock, screenshots, trail);
    }

    /// <summary>
    /// In town, opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a
    /// quest's state. Out of town the game alone is pictured.
    /// </summary>
    /// <param name="moment">The moment in a few words (the picture is named after it).</param>
    /// <param name="cancellationToken">Ends the waits.</param>
    // (Never out in the field: the log covers half the window, and opened and shut took 0.8 to 1.5 s with nothing watched, beside
    // Endugu's Soul Killers too, run3865 18:35:55, 22 December 2026. The bot's log has the quest's state in words.)
    public async Task TakeAsync(string moment, CancellationToken cancellationToken = default)
    {
        if (_panels.Reader.ReadMainPlayer()?.Area.IsTown() != true)
        {
            Picture(moment);
            return;
        }

        _panels.ClosePanels();
        // (Pressed again when the menu a speech ends in took the key: every picture after a talk showed Alkor's menu and no quest
        // log, after the whole 700 ms, run3867 18:54:06. The cap is for a key the game missed; then the frames it takes to draw it.)
        if (await NpcMenu.PressAsync(_panels.Reader, _input, _clock, () => _input.Press(_keys.Keys.QuestLog), () => _panels.Reader.ReadMenus().QuestLog,
                TimeSpan.FromMilliseconds(700), "ProofQuestLog", cancellationToken).ConfigureAwait(false))
            await _clock.DelayAsync(GameFrames.ClickTaken, "ProofQuestLog", cancellationToken).ConfigureAwait(false);
        Picture(moment);
        // The trail's picture is captured behind the flow, a frame later: the log stays open until it is taken. (Every
        // "after Duriel" proof showed the town, the log shut before its picture, 19 December 2026.)
        if (_trail.Folder is not null)
            _screenshots.Flush();
        _panels.ClosePanels();
    }

    private void Picture(string moment)
    {
        if (_trail.Folder is null)
            _screenshots.Screenshot(moment);
        else
            _trail.Proof(moment);
    }
}
