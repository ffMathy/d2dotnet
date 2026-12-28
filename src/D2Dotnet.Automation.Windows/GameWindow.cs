using System.Diagnostics;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot at stage 17 of the architecture's migration: public, the clock and the log (the bot's static Clock
// and Bot.Log) given to it, Native now Interop; otherwise unchanged. Stage 21: it is the panels' IClientArea.

/// <summary>
/// The game window, and where a world position is on screen. The game draws the world isometrically around the player
/// at the centre of its client area: one subtile is 19.8 by 9.9 pixels at a client height of 720, in proportion at
/// other heights.
/// </summary>
public sealed partial class GameWindow : D2Dotnet.Automation.Steps.IClientArea
{
    private const double SubtileWidth = 19.8, SubtileHeight = 9.9, ReferenceHeight = 720;

    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    private GameWindow(nint handle, IGameClock clock, ILogger? logger)
    {
        Handle = handle;
        _clock = clock;
        _logger = logger ?? NullLogger.Instance;
    }

    public nint Handle { get; }

    /// <summary>Pixels above a unit's feet to aim at, so the cursor lands on its body (calibrated at start).</summary>
    public int AimHeight { get; set; }

    /// <summary>The game's main window; its waits on <paramref name="clock"/>, its lines to <paramref name="logger"/>.</summary>
    public static GameWindow Of(uint processId, IGameClock clock, ILogger<GameWindow>? logger = null)
    {
        var handle = Process.GetProcessById((int)processId).MainWindowHandle;
        if (handle == 0)
            throw new InvalidOperationException("The game has no main window.");
        return new GameWindow(handle, clock, logger);
    }

    /// <summary>The window of <paramref name="handle"/> (a test's hidden window of the game's size).</summary>
    public static GameWindow FromHandle(nint handle, IGameClock clock, ILogger<GameWindow>? logger = null) =>
        new(handle, clock, logger);

    /// <summary>
    /// The client area on screen: its top-left corner and size. A minimized window (empty, its menus out of reach of
    /// clicks) is restored first, without taking the focus.
    /// </summary>
    public (int X, int Y, int Width, int Height) ClientArea()
    {
        if (Interop.IsIconic(Handle))
        {
            LogRestoring(_logger);
            Interop.ShowWindow(Handle, Interop.SwShowNoActivate);
            // (Until it is restored; a second, the fixed wait it was, caps it.)
            for (var since = _clock.Time.GetTimestamp(); Interop.IsIconic(Handle) && _clock.Time.GetElapsedTime(since) < TimeSpan.FromSeconds(1);)
                _clock.Sleep(GameFrames.One, "GameWindow.ClientArea");
        }

        Interop.GetClientRect(Handle, out var rect);
        var origin = new Interop.PointI();
        Interop.ClientToScreen(Handle, ref origin);
        return (origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    /// <summary>
    /// A screen point as the game sees it: the bot runs DPI unaware, in scaled pixels, and the game (DPI aware) in the
    /// monitor's real ones (at 150% scaling a point is half as far again from the corner).
    /// </summary>
    public (int X, int Y) ToPhysical((int X, int Y) screen)
    {
        // (Windows' LogicalToPhysicalPointForPerMonitorDPI leaves the point as it is here: scaled by the window's DPI,
        // about the primary monitor's corner.)
        var scale = Interop.GetDpiForWindow(Handle) / 96.0;
        return scale <= 0 ? screen : ((int)Math.Round(screen.X * scale), (int)Math.Round(screen.Y * scale));
    }

    /// <summary>A screen point in the client area in the game's real pixels, packed as a mouse message's lParam.</summary>
    public nint InClientPhysical((int X, int Y) screen)
    {
        var (x, y, _, _) = ClientArea();
        var origin = ToPhysical((x, y));
        var at = ToPhysical(screen);
        return (nint)(((at.Y - origin.Y) << 16) | ((at.X - origin.X) & 0xFFFF));
    }


    /// <summary>Where <paramref name="target"/> (world subtiles) is on screen, seen from a player at <paramref name="player"/>.</summary>
    // Two overloads of three parameters, as in the SampleBot (a 0.x preview: no binary compatibility to keep yet).
#pragma warning disable RS0027
    public (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0)
#pragma warning restore RS0027
    {
        var (x, y, width, height) = ClientArea();
        var scale = height / ReferenceHeight;
        var dx = target.X - player.X;
        var dy = target.Y - player.Y;
        return (
            x + width / 2 + (int)Math.Round((dx - dy) * SubtileWidth * scale),
            y + height / 2 + (int)Math.Round((dx + dy) * SubtileHeight * scale) - (int)Math.Round(aimHeight * scale));
    }

    /// <summary>
    /// Where a point given in the original game's pixels from <paramref name="target"/>'s spot is on screen: a selection
    /// box's middle (objects.txt, lvlwarp.txt). The original drew a subtile 32 by 16 pixels; this projection draws it
    /// <see cref="SubtileWidth"/> twice wide, so an original pixel is SubtileWidth / 16 of the reference pixels.
    /// </summary>
    public (int X, int Y) ToScreen(Point player, Point target, (int X, int Y) originalPixels)
    {
        var (_, _, _, height) = ClientArea();
        var (x, y) = ToScreen(player, target);
        var scale = height / ReferenceHeight * SubtileWidth / 16;
        return (x + (int)Math.Round(originalPixels.X * scale), y + (int)Math.Round(originalPixels.Y * scale));
    }

    /// <summary>
    /// True when the screen point is in the client area, clear of its edges, of the bottom panel and of the buttons the
    /// game shows over the world (<see cref="D2Dotnet.Automation.Steps.Panels.HdLayout.IsOnWorldButton"/>).
    /// </summary>
    public bool IsClickable((int X, int Y) point)
    {
        var (x, y, width, height) = ClientArea();
        return point.X > x + width * 0.05 && point.X < x + width * 0.95 && point.Y > y + height * 0.05 && point.Y < y + height * 0.82
            && !D2Dotnet.Automation.Steps.Panels.HdLayout.Default.IsOnWorldButton(
                (point.X - x - width / 2.0) * 2160 / height, (point.Y - y - height / 2.0) * 2160 / height, width / 2.0 * 2160 / height);
    }

    /// <summary>True when the screen point is in the client area, wherever in it: also on the bottom panel, a button or the edge.</summary>
    internal bool IsInside((int X, int Y) point)
    {
        var (x, y, width, height) = ClientArea();
        return point.X >= x && point.X < x + width && point.Y >= y && point.Y < y + height;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The game window was minimized: restoring it.")]
    private static partial void LogRestoring(ILogger logger);
}
