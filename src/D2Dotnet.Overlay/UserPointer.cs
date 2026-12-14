using System.Runtime.InteropServices;

namespace D2Dotnet.Overlay;

/// <summary>
/// Where the user's own mouse pointer is, only ever read (nothing here or anywhere moves it). The bot's aim is not it: the
/// input hook tells that to the game alone, in the game's process.
/// </summary>
internal static class UserPointer
{
    /// <summary>
    /// The pointer in the client area of <paramref name="window"/> (its pixels), or null when it is elsewhere or another
    /// window covers that spot. The overlay itself, which lets every click through, covers nothing.
    /// </summary>
    public static System.Drawing.Point? Over(nint window)
    {
        if (!GetCursorPos(out var at) || GetAncestor(WindowFromPoint(at), Root) != window)
            return null;
        if (!ScreenToClient(window, ref at) || !GetClientRect(window, out var client))
            return null;
        return at.X >= 0 && at.Y >= 0 && at.X < client.Right && at.Y < client.Bottom ? new System.Drawing.Point(at.X, at.Y) : null;
    }

    private const uint Root = 2; // GA_ROOT

    [StructLayout(LayoutKind.Sequential)]
    private struct PointI
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectI
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointI point);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(PointI point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint window, ref PointI point);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out RectI rect);
}
