using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's ClickTargets.Click (its search on the screen) at stage 18 of the architecture's migration: the
// bot's input, hover read, window, player, learned points and log given to it, the lines in the same words through
// [LoggerMessage]. Otherwise unchanged. It is registered only when no hook is installed (AddWindowsGameInput, was AddUnitTargeting); with the
// hook in, nothing searches the screen for a unit (principle 5), but for the SampleBot's last try at a corpse, which
// UnitClicks makes one of its own for (stage 69; was ClickTargets).

/// <summary>
/// Where a unit is clicked without the hook: its spot (read from the game's memory) projected on screen, plus the
/// point of its kind's selection box, in the original game's pixels from the spot. The point comes from the game data
/// (objects.txt's and lvlwarp.txt's selection boxes), or, for a kind whose data point the game does not take (or that
/// has none: items, corpses, NPCs), from a search made once: the first point round the spot the game says is the unit,
/// kept per kind (in %LOCALAPPDATA%\D2Dotnet\click-points.txt) and used straight away from then on. One hover check at
/// that point before each click.
/// </summary>
public sealed partial class ScreenSearchTargeter : IUnitTargeter
{
    private readonly IGameInput _input;
    private readonly Func<HoveredUnit?> _readHover;
    private readonly GameWindow _window;
    private readonly Func<Point> _playerPosition;
    private readonly ILearnedClickStore _learned;
    private readonly ILogger _logger;

    /// <summary>A targeter that finds units under the cursor.</summary>
    /// <param name="input">The input the peeks and clicks go through.</param>
    /// <param name="readHover">Reads the game's hovered unit (<c>GameReader.ReadHover</c>).</param>
    /// <param name="window">The game's window, which projects a unit's spot on the screen.</param>
    /// <param name="playerPosition">Where the character stands now (read afresh at each call).</param>
    /// <param name="learned">The points learned for each kind of unit.</param>
    /// <param name="logger">Where the search's lines go.</param>
    public ScreenSearchTargeter(IGameInput input, Func<HoveredUnit?> readHover, GameWindow window, Func<Point> playerPosition,
        ILearnedClickStore learned, ILogger<ScreenSearchTargeter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(readHover);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(playerPosition);
        ArgumentNullException.ThrowIfNull(learned);
        (_input, _readHover, _window, _playerPosition, _learned) = (input, readHover, window, playerPosition, learned);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Clicks the unit once the game says it is under the cursor at its kind's point; learns the point first (one
    /// search) when the known one is not on it. False when the unit could not be found under the cursor at all.
    /// <paramref name="aim"/>, when given, takes the place of the unit's data point.
    /// </remarks>
    /// <para>The search waits on nothing (its peeks are the input's): its task is complete when it returns (stage 60).</para>
    public Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, (int X, int Y)? aim = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Search(aim is null ? unit : unit with { ClickPoint = aim }, onScreen: false, button));
    }

    /// <summary>Nothing is held: without the hook the game picks the hovered unit from the cursor alone.</summary>
    public IDisposable Hold(UnitRef unit) => NothingHeld.Instance;

    /// <summary>The search of <see cref="InteractAsync"/>, wider when <paramref name="onScreen"/>.</summary>
    /// <param name="unit">The unit.</param>
    /// <param name="onScreen">
    /// Found on the screen even with the hooks (the hovered unit written over took no effect on the Worldstone Keep's
    /// entrance: three clicks, still on Arreat Summit): the wide search, and a warp tile of any id taken.
    /// </param>
    /// <param name="button">The button.</param>
    public bool Search(UnitRef unit, bool onScreen, MouseButton button = MouseButton.Left)
    {
        var (key, type, id, position, dataPoint, fallback) = (unit.Kind, unit.Type, unit.Id, unit.Position, unit.ClickPoint, unit.SearchFrom);

        // (On the screen, a warp tile of any id: the Worldstone Keep's entrance was never under the cursor by its own
        // id, the game's own tile there has another.)
        bool Under((int X, int Y) at) => _input.Peek(at, _readHover) is { } hover && hover.Type == type
            && (hover.Id == id || onScreen && type == UnitType.Tile && Logged(hover.Id));
        bool Logged(UnitId other)
        {
            LogOtherTile(_logger, key, other, id);
            return true;
        }

        var point = _learned.TryGetClickPoint(key, out var learned) ? learned : dataPoint ?? fallback;
        var screen = _window.ToScreen(_playerPosition(), position, point);
        if (Under(screen))
        {
            Press(screen, button);
            return true;
        }

        // Not there: search round the spot once (up to 150 of the original pixels up, 40 either side), and keep what
        // the game took for this kind.
        var me = _playerPosition();
        var seen = new HashSet<string>();
        foreach (var candidate in Candidates(fallback, wide: onScreen))
        {
            var at = _window.ToScreen(me, position, candidate);
            if (!_window.IsClickable(at))
                continue;
            if (!Under(at))
            {
                if (onScreen && _input.Peek(at, _readHover) is { } h)
                    seen.Add($"{h.Type} {h.Id}");
                continue;
            }
            if (!_learned.TryGetClickPoint(key, out var old) || old != candidate)
            {
                _learned.SetClickPoint(key, candidate);
                LogLearned(_logger, key, candidate);
            }

            Press(at, button);
            return true;
        }

        if (onScreen)
            LogNotFound(_logger, key, id, seen.Count == 0 ? "nothing" : string.Join(", ", seen));
        return false;
    }

    private void Press((int X, int Y) at, MouseButton button)
    {
        _input.AimAt(at);
        if (button == MouseButton.Right)
            _input.RightClick();
        else
            _input.LeftClick();
    }

    /// <summary>
    /// The search's points: from the starting point outwards, up the unit (most are clicked on their middle). (Wide: up
    /// to 300 up and 120 either side, every 20, for a warp the hooked click could not take.)
    /// </summary>
    public static IEnumerable<(int X, int Y)> Candidates((int X, int Y) start, bool wide = false)
    {
        var points = new List<(int X, int Y)>();
        var (up, side, step) = wide ? (300, 120, 20) : (150, 40, 10);
        for (var dy = 0; dy >= -up; dy -= step)
        {
            for (var dx = -side; dx <= side; dx += step)
                points.Add((dx, dy));
        }

        return points.OrderBy(p => Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y));
    }

    private sealed class NothingHeld : IDisposable
    {
        public static readonly NothingHeld Instance = new();

        public void Dispose()
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Under the cursor for the {Key}: a tile {Other}, not {Id}.")]
    private static partial void LogOtherTile(ILogger logger, string key, UnitId other, UnitId id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Learned where to click a {Key}: {Candidate} original pixels from its spot.")]
    private static partial void LogLearned(ILogger logger, string key, (int X, int Y) candidate);

    [LoggerMessage(Level = LogLevel.Information, Message = "Searching the screen for the {Key} ({Id}): under the cursor only {Seen}.")]
    private static partial void LogNotFound(ILogger logger, string key, UnitId id, string seen);
}
