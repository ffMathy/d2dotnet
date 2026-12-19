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

    /// <summary>Opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a quest's state.</summary>
    /// <param name="moment">The moment in a few words (the picture is named after it).</param>
    public void Take(string moment)
    {
        _panels.ClosePanels();
        NpcMenu.Shut(_panels.Reader, _input, _clock);
        _input.Press(_keys.Keys.QuestLog);
        // (Until its flag is up, 700 ms capping a key the game missed; then the frames it takes to draw it.)
        if (_clock.Poll(() => _panels.Reader.ReadMenus().QuestLog, TimeSpan.FromMilliseconds(700), "ProofQuestLog"))
            _clock.Sleep(GameFrames.ClickTaken, "ProofQuestLog");
        if (_trail.Folder is null)
            _screenshots.Screenshot(moment);
        else
        {
            _trail.Proof(moment);
            // The trail's picture is captured behind the flow, a frame later: the log stays open until it is taken. (Every
            // "after Duriel" proof showed the town, the log shut before its picture, 19 December 2026.)
            _screenshots.Flush();
        }

        _panels.ClosePanels();
    }
}
