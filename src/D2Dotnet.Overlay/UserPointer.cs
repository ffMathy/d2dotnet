using System.Drawing;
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
    public static System.Drawing.Point? Over(nint window) =>
        Look(window) is { At: { } at, Client: var client } ? new System.Drawing.Point(at.X - client.X, at.Y - client.Y) : null;

    /// <summary>The same on the screen, with the client area it is in and whether Windows shows a cursor there itself.</summary>
    public static PointerLook Look(nint window)
    {
        var corner = new PointI();
        if (!GetCursorPos(out var at) || !GetClientRect(window, out var size) || !ClientToScreen(window, ref corner))
            return default;
        var client = new Rectangle(corner.X, corner.Y, size.Right, size.Bottom);
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        // (Shown, and not as nothing: the game hides it by setting none.)
        var shown = GetCursorInfo(ref info) && (info.Flags & 1) != 0 && info.Cursor != 0;
        return new PointerLook(Within(new System.Drawing.Point(at.X, at.Y), client, GetAncestor(WindowFromPoint(at), Root), window), client, shown);
    }

    /// <summary><paramref name="at"/> when it is in <paramref name="client"/> (its right and bottom edge are outside) with <paramref name="window"/> the topmost there, else null.</summary>
    public static System.Drawing.Point? Within(System.Drawing.Point at, Rectangle client, nint topmost, nint window) =>
        topmost == window && client.Contains(at) ? at : null;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public PointI At;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointI point);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(PointI point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref PointI point);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out RectI rect);
}

/// <summary>A look at the user's pointer.</summary>
/// <param name="At">Where it is on the screen, when it is over the window; else null.</param>
/// <param name="Client">The window's client area on the screen.</param>
/// <param name="IsShown">Whether Windows shows a cursor at the pointer now.</param>
internal readonly record struct PointerLook(System.Drawing.Point? At, Rectangle Client, bool IsShown);
