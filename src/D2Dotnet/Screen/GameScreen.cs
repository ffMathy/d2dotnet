using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace D2Dotnet.Screen;

/// <summary>
/// Pictures of a running game's window, for seeing what the game shows (a bot can save one when something goes wrong).
/// The window is asked to draw itself into a bitmap (<c>PrintWindow</c> with full content), so it can be behind other
/// windows; a minimized window draws nothing (<see cref="Screenshot.IsBlank"/>). The picture is the client area in the
/// window's real pixels, whatever the display scaling.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class GameScreen
{
    private const uint PrintWindowClientOnly = 0x1, PrintWindowRenderFullContent = 0x2;
    private static readonly nint PerMonitorAwareV2 = -4;

    /// <summary>The client area of the main window of process <paramref name="processId"/>.</summary>
    /// <exception cref="InvalidOperationException">The process has no main window, or its client area is empty.</exception>
    /// <exception cref="Win32Exception">The picture could not be taken.</exception>
    public static Screenshot Capture(uint processId)
    {
        var window = Process.GetProcessById((int)processId).MainWindowHandle;
        if (window == 0)
            throw new InvalidOperationException($"Process {processId} has no main window.");
        return Capture(window);
    }

    /// <summary>The client area of <paramref name="window"/>.</summary>
    /// <exception cref="InvalidOperationException">The client area is empty.</exception>
    /// <exception cref="Win32Exception">The picture could not be taken.</exception>
    public static Screenshot Capture(nint window) => Capture(window, 0);

    /// <summary>
    /// The client area of <paramref name="window"/>, halved <paramref name="halvings"/> times by the graphics system before its
    /// pixels are read (a halftone shrink, as <see cref="Screenshot.Half"/> averages): only the small picture is copied out.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="halvings">How many times its width and height are halved.</param>
    /// <exception cref="InvalidOperationException">The client area is empty.</exception>
    /// <exception cref="Win32Exception">The picture could not be taken.</exception>
    // (A 4500 by 3000 window: its whole 54 MB copied out and halved twice in managed loops took some 300 ms of a core each frame;
    // the graphics system's shrink some 65 ms, 17 December 2026.)
    public static unsafe Screenshot Capture(nint window, int halvings)
    {
        // Measure and draw in the window's real pixels, not the scaled ones a DPI-unaware caller sees.
        var previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        try
        {
            if (!GetClientRect(window, out var client))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            int width = client.Right - client.Left, height = client.Bottom - client.Top;
            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("The window's client area is empty (is it minimized?).");

            var screen = GetDC(0);
            var memory = CreateCompatibleDC(screen);
            var info = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = width,
                Height = -height, // top-down rows
                Planes = 1,
                BitCount = 32,
            };
            var bitmap = CreateDIBSection(screen, &info, 0, out var bits, 0, 0);
            try
            {
                if (bitmap == 0)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                var old = SelectObject(memory, bitmap);
                var drawn = PrintWindow(window, memory, PrintWindowClientOnly | PrintWindowRenderFullContent);
                SelectObject(memory, old);
                if (!drawn)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());

                if (halvings <= 0)
                {
                    var pixels = new byte[width * height * 4];
                    new ReadOnlySpan<byte>((void*)bits, pixels.Length).CopyTo(pixels);
                    return new Screenshot(width, height, pixels);
                }

                return Shrunk(screen, memory, bitmap, width, height, halvings);
            }
            finally
            {
                if (bitmap != 0)
                    DeleteObject(bitmap);
                DeleteDC(memory);
                ReleaseDC(0, screen);
            }
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    // The picture in `full` (selected into no DC) drawn smaller into a second DIB section, and only that one read.
    private static unsafe Screenshot Shrunk(nint screen, nint memory, nint full, int width, int height, int halvings)
    {
        int small = Math.Max(1, width >> halvings), smallHeight = Math.Max(1, height >> halvings);
        var into = CreateCompatibleDC(screen);
        var info = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = small, Height = -smallHeight, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(screen, &info, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            var oldFull = SelectObject(memory, full);
            var oldSmall = SelectObject(into, bitmap);
            SetStretchBltMode(into, Halftone);
            SetBrushOrgEx(into, 0, 0, 0);
            var drawn = StretchBlt(into, 0, 0, small, smallHeight, memory, 0, 0, width, height, SourceCopy);
            SelectObject(into, oldSmall);
            SelectObject(memory, oldFull);
            if (!drawn)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            var pixels = new byte[small * smallHeight * 4];
            new ReadOnlySpan<byte>((void*)bits, pixels.Length).CopyTo(pixels);
            return new Screenshot(small, smallHeight, pixels);
        }
        finally
        {
            if (bitmap != 0)
                DeleteObject(bitmap);
            DeleteDC(into);
        }
    }

    private const int Halftone = 4;
    private const uint SourceCopy = 0x00CC0020;

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StretchBlt(nint into, int x, int y, int width, int height, nint from, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);

    [LibraryImport("gdi32.dll")]
    private static partial int SetStretchBltMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetBrushOrgEx(nint dc, int x, int y, nint previous);

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out ClientRect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(nint window, nint dc, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static unsafe partial nint CreateDIBSection(nint dc, BitmapInfoHeader* info, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint gdiObject);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint gdiObject);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);
}
