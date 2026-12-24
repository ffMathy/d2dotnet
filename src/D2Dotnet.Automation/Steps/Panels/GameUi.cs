using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's GameUi.cs at stage 21 of the architecture's migration: the bot's reader, data, input,
// window, player, key bindings, clock, calibration store and failure screenshot given to it; the constants are
// HdLayout's; its log lines in the same words through [LoggerMessage]; BotStopped is AutomationStoppedException (BotStopped
// was the SampleBot's alias of it); the deadlines read the clock's time (DateTime.UtcNow on the system clock, as before).
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>
/// Clicks on the game's panels at positions from the game's own layout files (data/global/ui/layouts/*hd.json), and
/// checks every click through memory: a point is spent only when the stat or skill goes up.
/// </summary>
/// <remarks>
/// <para>
/// The positions are <see cref="HdLayout"/>'s. How the game scales the layout to a window that is not 16:9, and whether
/// a widget's position is its corner or its centre, the files do not say: the first spent point tries the scales and
/// the points inside a button, and the one that works is kept (per window size, in the calibration store).
/// </para>
/// </remarks>
public sealed partial class GameUi
{
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameInput _input;
    private readonly IClientArea _window;
    private readonly Func<MainPlayer> _player;
    private readonly Func<KeyBindings> _keys;
    private readonly IGameClock _clock;
    private readonly IUiCalibrationStore _calibrations;
    private readonly Action<string> _failed;
    private readonly HdLayout _layout;
    private readonly ILogger _logger;

    private (Func<double> Scale, (int X, int Y) Inside)? _calibration;
    private bool _loaded;

    /// <summary>The game's panels, clicked through <paramref name="input"/> at <paramref name="layout"/>'s positions.</summary>
    /// <param name="reader">Reads the open panels.</param>
    /// <param name="data">The skills' places in the skill tree (skilldesc.txt).</param>
    /// <param name="input">The clicks and keys.</param>
    /// <param name="window">Where the game's client area is.</param>
    /// <param name="player">Reads the player afresh (their stats, points and skills).</param>
    /// <param name="keys">The game's key bindings (the character screen, the skill tree).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="calibrations">The calibration of each window size, kept between runs.</param>
    /// <param name="failed">Reports a point that could not be spent (logged with a screenshot).</param>
    /// <param name="layout">Where the panels and their buttons are.</param>
    /// <param name="logger">Where the points spent are logged.</param>
    public GameUi(GameReader reader, GameDatabase data, IGameInput input, IClientArea window, Func<MainPlayer> player,
        Func<KeyBindings> keys, IGameClock clock, IUiCalibrationStore calibrations, Action<string> failed, HdLayout layout,
        ILogger<GameUi>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(calibrations);
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(layout);
        (_reader, _data, _input, _window, _player, _keys, _clock, _calibrations, _failed, _layout) =
            (reader, data, input, window, player, keys, clock, calibrations, failed, layout);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Where the panels and their buttons are.</summary>
    public HdLayout Layout => _layout;

    // (The reader the panels' waits look at: the dialogs that open on a click.)
    internal GameReader Reader => _reader;

    // A dialog that opens on a click (the gold's amount, the smith's "Repair ...? Yes, No") has no menu flag: it is a widget
    // of the panel manager that was not shown before the click. The names of the widgets shown now, to wait on one more.
    internal HashSet<string> ShownWidgets() => [.. _reader.ReadWidgets().Where(w => w.Value.IsShown).Select(w => w.Key)];

    // Until a widget not in before is shown; false when the cap passed first. (Its name was never read: a "gave up" line in
    // the log, after the cap that was the fixed wait before, says the game shows that dialog some other way.)
    internal async Task<bool> WidgetShownAsync(HashSet<string> before, TimeSpan cap, string why, CancellationToken cancellationToken) =>
        await _clock.UntilAsync(() => _reader.ReadWidgets().Any(w => w.Value.IsShown && !before.Contains(w.Key)), cap, why,
            cancellationToken).ConfigureAwait(false);

    // The calibration of a window size, kept between runs: "scale index;inside x;inside y" in ui-<width>x<height>.txt
    // (IUiCalibrationStore).
    private (int Width, int Height) WindowSize()
    {
        var (_, _, width, height) = _window.ClientArea();
        return (width, height);
    }

    private void LoadCalibration()
    {
        if (_loaded)
            return;
        _loaded = true;
        try
        {
            var (width, height) = WindowSize();
            var kept = _calibrations.Load(width, height);
            _calibration = (Scales()[kept.ScaleIndex], (kept.InsideX, kept.InsideY));
        }
        catch (Exception e) when (e is IOException or FormatException or IndexOutOfRangeException or UnauthorizedAccessException)
        {
            // Not calibrated for this window size yet.
        }
    }

    private void SaveCalibration(int scaleIndex, (int X, int Y) inside)
    {
        var (width, height) = WindowSize();
        _calibrations.Save(width, height, new UiCalibration(scaleIndex, inside.X, inside.Y));
    }

    /// <summary>Spends one stat point on <paramref name="stat"/> (strength, dexterity, vitality or energy).</summary>
    public async Task<bool> SpendStatPointAsync(StatId stat, CancellationToken cancellationToken = default)
    {
        var index = Array.IndexOf([StatId.Strength, StatId.Dexterity, StatId.Vitality, StatId.Energy], stat);
        if (index < 0)
            throw new ArgumentException($"{stat} has no button.", nameof(stat));
        if ((_player().GetStat(StatId.StatPoints) ?? 0) == 0)
            return false;
        LoadCalibration();

        if (!await OpenPanelAsync(() => _reader.ReadMenus().Character, _keys().CharacterScreen, cancellationToken).ConfigureAwait(false))
            return false;
        var before = _player().BaseStats.GetValue(stat) ?? 0;
        var points = _player().GetStat(StatId.StatPoints) ?? 0;
        // (Until the points left have dropped too: the game raises the stat before it takes the point, and a loop that asked
        // again in between clicked for a point that was gone.)
        var done = await ClickUntilAsync(_layout.LeftAnchor, _layout.LeftPanel, (_layout.StatButtonX, _layout.StatButtonY[index]),
            () => (_player().BaseStats.GetValue(stat) ?? 0) > before && (_player().GetStat(StatId.StatPoints) ?? 0) < points, cancellationToken).ConfigureAwait(false);
        // (No settle after it: the point is seen spent in memory, and a click the game missed right after is tried again.)
        if (done) LogStatSpent(_logger, stat, before + 1); else _failed($"Could not spend a stat point on {stat}.");
        return done;
    }

    /// <summary>Spends one skill point on <paramref name="skill"/>, which must be in the character's skill tree.</summary>
    public async Task<bool> SpendSkillPointAsync(SkillId skill, CancellationToken cancellationToken = default)
    {
        if ((_player().GetStat(StatId.SkillPoints) ?? 0) == 0)
            return false;
        // A wrong guess in the skill tree can hit another skill; the stat buttons cannot, so they calibrate first.
        LoadCalibration();
        if (_calibration is null)
        {
            LogNotCalibrated(_logger, skill);
            return false;
        }

        var description = _data.Skills.Find(skill) is { } info ? _data.SkillDescriptions.Find(info.Description) : null;
        if (description is not { Page: >= 1 and <= 3, Row: >= 1 and <= 6, Column: >= 1 and <= 3 })
            throw new ArgumentException($"{skill} is not in a skill tree.", nameof(skill));

        if (!await OpenPanelAsync(() => _reader.ReadMenus().SkillTree, _keys().SkillTree, cancellationToken).ConfigureAwait(false))
            return false;
        // The tab of the skill's page: the tabs run from page 3 to page 1 (the Sorceress's first tab is Cold Spells,
        // page 3 in skilldesc.txt; their last is Fire Spells, page 1). Clicking the open tab changes nothing.
        var tab = 3 - description.Page;
        ClickAt(_layout.RightAnchor, _layout.RightPanel,
            (_layout.SkillTabX[tab] + _layout.SkillTabWidth / 2, _layout.SkillTabY + _layout.SkillTabHeight / 2), inside: (0, 0));
        // (The tab shown is in no flag the reader has: the frames the game takes a click in.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "GameUi.SpendSkillPoint", cancellationToken).ConfigureAwait(false);

        var before = LevelOf(skill);
        var points = _player().GetStat(StatId.SkillPoints) ?? 0;
        var others = _player().Skills.Where(k => k.Key != skill).ToDictionary(k => k.Key, k => k.Value.Level);
        var done = await ClickUntilAsync(_layout.RightAnchor, _layout.RightPanel,
            (_layout.SkillColumnX[description.Column - 1], _layout.SkillRowY[description.Row - 1]), () => LevelOf(skill) > before && (_player().GetStat(StatId.SkillPoints) ?? 0) < points,
            cancellationToken).ConfigureAwait(false);
        // (Until the points left have dropped too: Bash went to 17 at level 22 with the point still counted, and the next
        // click for the point that was gone was "Could not spend a skill point on Bash", run3700 04:13:37.)
        var hit = _player().Skills.Where(k => k.Key != skill && k.Value.Level > others.GetValueOrDefault(k.Key)).Select(k => k.Key).ToList();
        if (hit.Count > 0)
            throw new AutomationStoppedException($"A click meant for {skill} spent a point on {string.Join(", ", hit)}: the skill tree positions are off.");
        if (done) LogSkillSpent(_logger, skill, before + 1); else _failed($"Could not spend a skill point on {skill}.");
        return done;
    }

    /// <summary>
    /// Clicks a point of a left panel (the shop, the stash, the character stats), in the layout's reference pixels
    /// from the panel's corner; with the calibration the stat buttons found (by height, when none is kept yet).
    /// </summary>
    public void ClickLeftPanel((int X, int Y) point, bool right = false)
    {
        AimLeftPanel(point);
        if (right)
            _input.RightClick();
        else
            _input.LeftClick();
    }

    /// <summary>
    /// A right click with Shift held on a point of a left panel (as <see cref="ClickLeftPanel"/> has the point): on a vendor's
    /// potions it fills the belt, on their scrolls the tome.
    /// </summary>
    public void ShiftRightClickLeftPanel((int X, int Y) point)
    {
        AimLeftPanel(point);
        _input.RightClickStandingStill();
    }

    /// <summary>
    /// The cursor over a point of a left panel, without a click (as <see cref="ClickLeftPanel"/> has the point): the game is
    /// told the cursor moved there, so it shows what is under it (a shop's goods and their price).
    /// </summary>
    // (An aim alone is only kept for the next click or key: the game was told nothing, and no gamble at Jamella ever
    // showed a price, run2782: the shop panel's text stayed empty all through the second of each look.)
    public void HoverLeftPanel((int X, int Y) point) => _input.Peek(LeftPanelScreen(point), () => true);

    /// <summary>Where the next click or key aims: a point of a left panel (as <see cref="ClickLeftPanel"/> has it). The game is told nothing till then.</summary>
    public void AimLeftPanel((int X, int Y) point) => _input.AimAt(LeftPanelScreen(point));

    // A point of a left panel in screen pixels, with the calibration the stat buttons found (by height, when none is kept yet).
    private (int X, int Y) LeftPanelScreen((int X, int Y) point)
    {
        LoadCalibration();
        var (left, top, width, height) = _window.ClientArea();
        var s = _calibration?.Scale() ?? height / _layout.ReferenceHeight;
        var x = left + width * _layout.LeftAnchor.X + (_layout.LeftPanel.X + point.X) * s;
        var y = top + height * _layout.LeftAnchor.Y + (_layout.LeftPanel.Y + point.Y) * s;
        return ((int)Math.Round(x), (int)Math.Round(y));
    }

    /// <summary>Clicks a point of a right panel (the inventory, the skill tree), in reference pixels from its corner.</summary>
    public void ClickRightPanel((int X, int Y) point, bool right = false, bool shift = false)
    {
        LoadCalibration();
        var (left, top, width, height) = _window.ClientArea();
        var s = _calibration?.Scale() ?? height / _layout.ReferenceHeight;
        var x = left + width * _layout.RightAnchor.X + (_layout.RightPanel.X + point.X) * s;
        var y = top + height * _layout.RightAnchor.Y + (_layout.RightPanel.Y + point.Y) * s;
        _input.AimAt(((int)Math.Round(x), (int)Math.Round(y)));
        if (shift)
            _input.ShiftLeftClick();
        else if (right)
            _input.RightClick();
        else
            _input.LeftClick();
    }

    /// <summary>Closes the open panels with Esc.</summary>
    public async Task ClosePanelsAsync(CancellationToken cancellationToken = default)
    {
        var menus = _reader.ReadMenus();
        if (menus.Character || menus.SkillTree || menus.Inventory)
        {
            _input.PressKey(VirtualKeys.Escape);
            // (Until the panels are shut in memory; the second caps a game that missed the key, for the caller to see.)
            await _clock.UntilAsync(() => _reader.ReadMenus() is { Character: false, SkillTree: false, Inventory: false },
                TimeSpan.FromSeconds(1), "GameUi.ClosePanels", cancellationToken).ConfigureAwait(false);
        }
    }

    private int LevelOf(SkillId skill) => _player().Skills.TryGetValue(skill, out var points) ? points.Learned : -1;

    // False when it did not open: the points wait for the next quiet moment. (They stopped the bot, and the game was left for them: after the
    // Ancients at run2835, run3935 and run3976 02:00:05, 24 December 2026, where the key is answered late, 2.2 s at run3832 and 4.4 s at
    // run3786; over Malah's speech at run3785.)
    private async Task<bool> OpenPanelAsync(Func<bool> isOpen, KeyBinding key, CancellationToken cancellationToken)
    {
        if (isOpen())
            return true;
        // (Until the panel's flag is up; the 2 s cap a game that missed the key.)
        if (!await NpcMenu.PressAsync(_reader, _input, _clock, () => _input.Press(key), isOpen, TimeSpan.FromSeconds(2), "GameUi.OpenPanel", cancellationToken).ConfigureAwait(false))
        {
            // (What else was open, the widgets shown and what the character was doing, for its cause.)
            var me = _player();
            PanelNotOpen(_logger, key.ToString(), _reader.ReadMenus().ToString(),
                string.Join(", ", _reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name)), me.Mode.ToString(), me.Area.ToString());
            return false;
        }

        // (Its flag is up a frame before its buttons take a click.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "GameUi.OpenPanel", cancellationToken).ConfigureAwait(false);
        return true;
    }

    // Clicks a button and waits for done(); the first time, tries the scales and the points inside the button.
    private async Task<bool> ClickUntilAsync((double X, double Y) anchor, (int X, int Y) panel, (int X, int Y) button, Func<bool> done,
        CancellationToken cancellationToken)
    {
        var scales = Scales();
        // A known calibration is tried twice: a click right after the previous point can go unnoticed.
        var tries = _calibration is { } known
            ? [(Index: -1, known.Scale, known.Inside), (Index: -1, known.Scale, known.Inside)]
            : Enumerable.Range(0, scales.Length).SelectMany(i => _layout.ButtonInsides.Select(inside => (Index: i, Scale: scales[i], Inside: inside))).ToArray();
        foreach (var (index, scale, inside) in tries)
        {
            ClickAt(anchor, panel, button, inside, scale());
            // (Until the point is seen spent; 700 ms caps a click that missed the button, to try the next point.)
            if (await _clock.UntilAsync(done, TimeSpan.FromMilliseconds(700), "GameUi.ClickUntil", cancellationToken).ConfigureAwait(false))
            {
                if (_calibration is null)
                {
                    _calibration = (scale, inside);
                    SaveCalibration(index, inside);
                }

                return true;
            }
        }

        return false;
    }

    private void ClickAt((double X, double Y) anchor, (int X, int Y) panel, (int X, int Y) button, (int X, int Y) inside, double? scale = null)
    {
        var (left, top, width, height) = _window.ClientArea();
        var s = scale ?? (_calibration?.Scale() ?? height / _layout.ReferenceHeight);
        var x = left + width * anchor.X + (panel.X + button.X + inside.X) * s;
        var y = top + height * anchor.Y + (panel.Y + button.Y + inside.Y) * s;
        _input.AimAt(((int)Math.Round(x), (int)Math.Round(y)));
        _input.LeftClick();
    }

    // The scales a window can be drawn at: by its height, or by its tighter side when narrower than 16:9.
    private Func<double>[] Scales() =>
    [
        () => _window.ClientArea().Height / _layout.ReferenceHeight,
        () => Math.Min(_window.ClientArea().Width / _layout.ReferenceWidth, _window.ClientArea().Height / _layout.ReferenceHeight),
    ];

    [LoggerMessage(Level = LogLevel.Information, Message = "A panel did not open with {Key}: open {Menus}; shown {Widgets}; their mode {Mode}, in {Area}.")]
    private static partial void PanelNotOpen(ILogger logger, string key, string menus, string widgets, string mode, string area);

    [LoggerMessage(Level = LogLevel.Information, Message = "Spent a stat point on {Stat} ({Value}).")]
    private static partial void LogStatSpent(ILogger logger, StatId stat, int value);

    [LoggerMessage(Level = LogLevel.Information, Message = "Spent a skill point on {Skill} ({Level}).")]
    private static partial void LogSkillSpent(ILogger logger, SkillId skill, int level);

    [LoggerMessage(Level = LogLevel.Information, Message = "Not spending a skill point on {Skill} before a stat point has calibrated the panels.")]
    private static partial void LogNotCalibrated(ILogger logger, SkillId skill);
}
