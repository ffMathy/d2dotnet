using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Steps.Panels;

// Stage 69 (step 3) of docs/architecture.md: the SampleBot's Bot.ProofQuestLog (Bot.Diagnostics.cs) moved here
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
    /// The quest log's own lines (every act's, as quests.json words them), looked for in the interface while the log is open,
    /// with what is found logged: where the game keeps a quest's current line. Null: not looked for.
    /// </summary>
    public IReadOnlySet<string>? Lines { get; init; }

    /// <summary>Where the found lines are logged.</summary>
    public Microsoft.Extensions.Logging.ILogger? Logger { get; init; }

    // (The tries at a quest kept by the line its log shows, read from the game: the user, 17 December 2026. Where the game
    // keeps that line is not known yet: this finds it.)
    private void ProbeLines()
    {
        if (Lines is not { Count: > 0 } lines || Logger is not { } logger)
            return;
        // (Any text under a widget named for the quests, and any that holds a line's first words: none matched a line whole at
        // 14:50, formatting or line breaks in it perhaps.)
        var starts = lines.Select(l => l.Length > 24 ? l[..24] : l).ToList();
        // (A text widget's own text is at +0x88, 14:55: "Quest Log" in the Title, "I" to "V" in the act tabs.)
        var found = _panels.Reader.FindWidgetTexts((path, offset, t) => offset == 0x88 && path.Contains("QuestLog", StringComparison.Ordinal)
            || starts.Exists(s => t.Contains(s, StringComparison.Ordinal)));
        var shown = _panels.Reader.ReadWidgets().Where(w => w.Value.IsShown).Select(w => w.Key);
        Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(logger, "Quest log lines in the interface: {Found}. Panels shown: {Shown}.",
            found.Count == 0 ? "none" : string.Join("; ", found.Select(f => $"{f.Path} +0x{f.Offset:X}: \"{f.Text.ReplaceLineEndings(" | ")}\"")),
            string.Join(", ", shown));
    }

    /// <summary>Opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a quest's state.</summary>
    /// <param name="moment">The moment in a few words (the picture is named after it).</param>
    public void Take(string moment)
    {
        _panels.ClosePanels();
        _input.Press(_keys.Keys.QuestLog);
        // (Until its flag is up, 700 ms capping a key the game missed; then the frames it takes to draw it.)
        if (_clock.Poll(() => _panels.Reader.ReadMenus().QuestLog, TimeSpan.FromMilliseconds(700), "ProofQuestLog"))
            _clock.Sleep(GameFrames.ClickTaken, "ProofQuestLog");
        ProbeLines();
        if (_trail.Folder is null)
            _screenshots.Screenshot(moment);
        else
            _trail.Proof(moment);
        _panels.ClosePanels();
    }
}
