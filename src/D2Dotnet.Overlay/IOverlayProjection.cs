using D2Dotnet.Automation.Windows;

namespace D2Dotnet.Overlay;

/// <summary>Where a world position is in the overlay's pixels (the game window's client area's).</summary>
public interface IOverlayProjection
{
    /// <summary>Where <paramref name="target"/> (world subtiles) is in the client area, seen from a player at <paramref name="player"/>.</summary>
    (int X, int Y) ToClient(Point player, Point target);

    /// <summary>The client area's height, in pixels.</summary>
    int ClientHeight { get; }
}

/// <summary>The projection of the game window: the game draws the world isometrically round them, at the client area's middle.</summary>
public sealed class GameWindowProjection : IOverlayProjection
{
    private readonly GameWindow _window;

    /// <summary>The projection of <paramref name="window"/>.</summary>
    public GameWindowProjection(GameWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
    }

    /// <inheritdoc/>
    public (int X, int Y) ToClient(Point player, Point target)
    {
        var (x, y, _, _) = _window.ClientArea();
        var (sx, sy) = _window.ToScreen(player, target);
        return (sx - x, sy - y);
    }

    /// <inheritdoc/>
    public int ClientHeight => _window.ClientArea().Height;
}
