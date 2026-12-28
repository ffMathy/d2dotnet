using System.Collections.Immutable;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot's Bot at stage 69 of the architecture's migration (step 2), with their comments: Aim (the
// halfway retry, Bot.Core.cs), AimHeightFor, _aimHeights, _aimMisses, AimHeights and Calibrate (Bot.Monsters.cs), and
// ILegacyAttack.AimHeightFor's rule (the window's AimHeight when the hover override is in, else the probe: Bot.Combat.cs).
// The input, window, reader, player and targeter are given to it; the lines go through ILogger in the same words. The
// aim goes through IGameInput.AimAt (the hook tells the game), never the real pointer.

/// <summary>
/// Aims at the game's window: a point of the world projected on it (<see cref="GameWindow.ToScreen(Point, Point, int)"/>),
/// and how far above a monster's feet to aim, found by reading back what the game hovers.
/// </summary>
public sealed partial class GameWindowAim : IScreenAim, IAimCalibration
{
    private readonly IGameInput _input;
    private readonly GameWindow _window;
    private readonly GameReader _reader;
    private readonly Func<Point> _playerPosition;
    private readonly IUnitTargeter _targeter;
    private readonly ILogger _logger;

    // How far above the feet each monster class is hovered (found once per class): a cast with the cursor on the monster
    // goes at it; one on the ground beside it goes where the cursor is.
    private readonly Dictionary<MonsterId, int> _aimHeights = [];
    private readonly Dictionary<MonsterId, int> _aimMisses = [];
    private static readonly ImmutableArray<int> AimHeights = [55, 35, 75, 20];

    /// <summary>The aim at <paramref name="window"/>, told to the game through <paramref name="input"/>.</summary>
    /// <param name="input">The aim, and the peeks that read back what is hovered.</param>
    /// <param name="window">The game's window, which projects the world on the screen.</param>
    /// <param name="reader">Reads the hovered unit and the monsters.</param>
    /// <param name="playerPosition">Where the character stands now (read afresh at each call).</param>
    /// <param name="targeter">How units are clicked: through memory (the hover held by the bot) or on the screen.</param>
    /// <param name="logger">Where the heights found are logged.</param>
    public GameWindowAim(IGameInput input, GameWindow window, GameReader reader, Func<Point> playerPosition, IUnitTargeter targeter,
        ILogger<GameWindowAim>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(playerPosition);
        ArgumentNullException.ThrowIfNull(targeter);
        (_input, _window, _reader, _playerPosition, _targeter) = (input, window, reader, playerPosition, targeter);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public (int X, int Y) Aim(Point player, Point target, int aimHeight)
    {
        // (With the hook the game is told the cursor wherever the spot is, off the window too, and makes the right spot of it: brought halfway there, ten hops of 21 to 24 steps
        // landed 9 to 17 short, "out of the line of 13" at Baal's mummies among them, and a blast laid that far off fell halfway; run4296, 28 December 2026.)
        if (_targeter is MemoryUnitTargeter)
        {
            var spot = InReach(player, target, at => _window.ToScreen(player, at, aimHeight) is var on && (!_window.IsInside(on) || _window.IsClickable(on)));
            var told = _window.ToScreen(player, spot, aimHeight);
            _input.AimAtWorld(told);
            return told;
        }

        var screen = _window.ToScreen(player, target, aimHeight);
        if (!_window.IsClickable(screen))
        {
            // Off screen or over the bottom panel: aim at the same direction, closer.
            var halfway = new Point((player.X + target.X) / 2, (player.Y + target.Y) / 2);
            if (halfway != target && halfway != player)
                return Aim(player, halfway, aimHeight);
        }

        // (With the hook, above, a cast at a unit goes at the hovered unit the bot holds, and one at the ground at the cursor the
        // game is told: its press and release can go together. Without it, the game has to see the unit there.)
        _input.AimAt(screen);
        return screen;
    }

    // The target itself when it can be aimed at, else (the bottom panel or a button lies over it) the farthest spot on the way to it that can; the target with none.
    internal static Point InReach(Point player, Point target, Func<Point, bool> open)
    {
        var steps = (int)Math.Ceiling(player.DistanceTo(target));
        for (var left = steps; left > 0; left--)
        {
            var at = new Point((int)Math.Round(player.X + (target.X - player.X) * (double)left / steps), (int)Math.Round(player.Y + (target.Y - player.Y) * (double)left / steps));
            if (open(at))
                return at;
        }

        return target;
    }

    /// <inheritdoc/>
    public (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0) => _window.ToScreen(player, target, aimHeight);

    /// <inheritdoc/>
    /// <remarks>
    /// (ClassCombat.Attack's height: found on the screen without the hook, the window's own with it; the hover override
    /// is the memory targeter's.)
    /// </remarks>
    public int AimHeightFor(Monster monster) => _targeter is MemoryUnitTargeter ? _window.AimHeight : ProbeHeight(monster);

    /// <summary>
    /// The height above its feet to aim at the monster: the one that puts it under the cursor (read back from the game,
    /// once per class); else low (15), so a missile at least flies along the ground at it. The one height for every
    /// class missed Act 4's Doom Knights and Gropers: the point above them was the ground behind, and Fire Balls flew
    /// past.
    /// </summary>
    private int ProbeHeight(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        if (_aimHeights.TryGetValue(monster.Class, out var known))
            return known;
        var player = _playerPosition();
        foreach (var height in AimHeights)
        {
            var aim = Aim(player, monster.Position, height);
            if (_input.Peek(aim, _reader.ReadHover) is { } hover && hover.Id == monster.Id)
            {
                _aimHeights[monster.Class] = height;
                if (height != _window.AimHeight)
                    LogHovered(_logger, monster.Class, height);
                return height;
            }
        }

        // Not found this time (it moved, it was dark): low for now, and looked for again (three times, then kept low).
        if ((_aimMisses[monster.Class] = _aimMisses.GetValueOrDefault(monster.Class) + 1) >= 3)
            _aimHeights[monster.Class] = 15;
        return 15;
    }

    /// <summary>
    /// Checks the screen mapping by putting the cursor on a nearby unit and reading back what is hovered, and finds how
    /// far above a unit's feet to aim (about 20 to 100 pixels at a height of 720 hover a unit).
    /// </summary>
    public void Calibrate()
    {
        var units = _reader.ReadMonsters()
            .Where(m => _playerPosition().DistanceTo(m.Position) is > 2 and < 16)
            .OrderBy(m => _playerPosition().DistanceTo(m.Position))
            .Take(5)
            .ToList();
        foreach (var unit in units)
        {
            foreach (var height in new[] { 55, 40, 75, 25, 90 })
            {
                var player = _playerPosition();
                if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == unit.Id) is not { } now)
                    break;
                var aim = Aim(player, now.Position, height);
                if (_input.Peek(aim, _reader.ReadHover) is { } hover && hover.Id == unit.Id)
                {
                    _window.AimHeight = height;
                    LogMappingChecked(_logger, unit.Class, height);
                    return;
                }
            }
        }

        // Moving or unlit monsters are often not hovered in time; the mapping was checked on town NPCs, so go on.
        _window.AimHeight = 55;
        if (units.Count == 0)
            LogNoUnitToCheck(_logger);
        else
            LogNoneHovered(_logger, string.Join(", ", units.Select(u => u.Class)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Class} is hovered {Height} pixels above its feet.")]
    private static partial void LogHovered(ILogger logger, MonsterId @class, int height);

    [LoggerMessage(Level = LogLevel.Information, Message = "Screen mapping checked on {Class}: aiming {Height} pixels above the feet.")]
    private static partial void LogMappingChecked(ILogger logger, MonsterId @class, int height);

    [LoggerMessage(Level = LogLevel.Information, Message = "No unit nearby to check the screen mapping with; aiming 55 pixels above the feet.")]
    private static partial void LogNoUnitToCheck(ILogger logger);

    // (The line in Bot.Calibrate's words, "Warning:" and all, as the log's readers know it.)
#pragma warning disable SYSLIB1012
    [LoggerMessage(Level = LogLevel.Information, Message = "Warning: the cursor hovered none of {Units}; aiming 55 pixels above the feet.")]
#pragma warning restore SYSLIB1012
    private static partial void LogNoneHovered(ILogger logger, string units);
}
