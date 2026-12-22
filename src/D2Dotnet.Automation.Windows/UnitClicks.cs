using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's ClickTargets (ClickTargets.cs) at stage 69 of the architecture's migration (step 2), with its
// comments; Bot.Core's NewScreenSearch is its own search here. The targeter, input, reader, window, player, learned points
// and log are given to it. A click by unit is a UnitRef (was the key, type, id, position, data point and fallback). The
// --record input's Targeted call is ITargetObserver, called when the input is one.

/// <summary>
/// Clicks units with the targeter registered for the hook (.claude/rules, "Input"): with the hook in the game, through its
/// memory (<see cref="MemoryUnitTargeter"/>), the unit written in as the game's hovered unit while the click goes; without
/// it, searched for on the screen (<see cref="ScreenSearchTargeter"/>). The screen is searched with the hook in only when
/// a click asks for it (their corpse's fifth try).
/// </summary>
public sealed class UnitClicks : IUnitClicks, IRepeatedUnitClicks
{
    private readonly IUnitTargeter _targeter;
    private readonly IGameInput _input;
    private readonly Func<ScreenSearchTargeter> _newSearch;
    private ScreenSearchTargeter? _onScreen;

    /// <summary>Clicks through <paramref name="targeter"/>; a search on the screen of its own made only when asked for.</summary>
    /// <param name="targeter">The targeter registered for the hook.</param>
    /// <param name="input">The input the clicks go through (told of each unit targeted when it is an <see cref="ITargetObserver"/>).</param>
    /// <param name="readHover">Reads the game's hovered unit (<c>GameReader.ReadHover</c>), for a search on the screen.</param>
    /// <param name="window">The game's window, which projects a unit's spot on the screen.</param>
    /// <param name="playerPosition">Where the character stands now (read afresh at each call).</param>
    /// <param name="learned">The points learned for each kind of unit.</param>
    /// <param name="searchLogger">Where a search's lines go.</param>
    public UnitClicks(IUnitTargeter targeter, IGameInput input, Func<HoveredUnit?> readHover, GameWindow window, Func<Point> playerPosition,
        ILearnedClickStore learned, ILogger<ScreenSearchTargeter>? searchLogger = null)
    {
        ArgumentNullException.ThrowIfNull(targeter);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(readHover);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(playerPosition);
        ArgumentNullException.ThrowIfNull(learned);
        (_targeter, _input) = (targeter, input);
        // (Was Bot.NewScreenSearch: a search on the screen for units, over the bot's input, window, player and learned points.)
        _newSearch = () => new ScreenSearchTargeter(input, readHover, window, playerPosition, learned, searchLogger);
    }

    // The search on the screen: the bot's targeter without the hook. With the hook in, one of its own, made only for a
    // click asked for on the screen (the corpse's last try); the provider never registers one beside a hook.
    private ScreenSearchTargeter Search => _targeter as ScreenSearchTargeter ?? (_onScreen ??= _newSearch());

    /// <inheritdoc/>
    public async Task<bool> ClickAsync(UnitRef unit, bool onScreen = false, CancellationToken cancellationToken = default)
    {
        // With the hooks in the game: no point needed at all. The unit is made the game's hovered unit (written into
        // its memory over and over while the click goes) and the game acts on it wherever the cursor is. (The targeter
        // clicks through memory exactly when the hook is in: AddWindowsGameInput, stage 19.)
        if (_targeter is MemoryUnitTargeter && !onScreen)
        {
            await InteractAsync(unit, cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }

        return Search.Search(unit, onScreen);
    }

    /// <inheritdoc/>
    /// <remarks>Andariel's door, 32 subtiles off, opened this way with nothing under the cursor.</remarks>
    public Task InteractAsync(UnitRef unit, bool right = false, (int X, int Y)? aim = null, CancellationToken cancellationToken = default)
    {
        var memory = _targeter as MemoryUnitTargeter ?? throw new InvalidOperationException("No hooks in the game.");
        (_input as ITargetObserver)?.Targeted(unit.Type, unit.Id);
        return memory.InteractAsync(new UnitRef(unit.Type, unit.Id, unit.Position), right ? MouseButton.Right : MouseButton.Left, aim, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int> InteractUntilAsync(UnitRef unit, Func<bool> done, TimeSpan atMost, CancellationToken cancellationToken = default)
    {
        var memory = _targeter as MemoryUnitTargeter ?? throw new InvalidOperationException("No hooks in the game.");
        (_input as ITargetObserver)?.Targeted(unit.Type, unit.Id);
        return memory.InteractUntilAsync(new UnitRef(unit.Type, unit.Id, unit.Position), done, atMost, cancellationToken);
    }
}
