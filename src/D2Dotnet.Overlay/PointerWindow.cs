using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace D2Dotnet.Overlay;

/// <summary>
/// The user's pointer over the game, which hides it: a small layered window with its picture, that lets every click
/// through, never takes the focus, and is only moved to where the pointer is. The pointer itself is only read.
/// </summary>
/// <remarks>
/// On a thread of its own, in the screen's own pixels whatever its scaling: the overlay's frame takes 9 ms, and a pointer
/// that waits for it lags. Windows tells the window of each move of the mouse (raw input, only listened to), and moving a
/// small window draws nothing anew, so it is one picture of the screen behind the hand at most. A real Windows cursor would be none
/// behind, but only the game's own thread can set one over its window: that takes more code in the game, to be undone.
/// Being a window of its own, it is in no screenshot: those are the game's and the overlay's last frame.
/// </remarks>
internal sealed class PointerWindow : Form
{
    private readonly Func<PointerLook> _look;
    private readonly Func<int, int, PointerPicture> _make;
    private readonly TimeProvider _time;
    private readonly PointerShow _show = new();
    // (For what is not a move of the mouse: the game hid its cursor, another window came over it.)
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private PointerPicture? _picture;
    private (int Height, int Dpi) _for;
    private System.Drawing.Point? _at;

    /// <summary>A pointer where <paramref name="look"/> says, its picture made by <paramref name="make"/> for the window's height and the screen's dpi.</summary>
    public PointerWindow(Func<PointerLook> look, Func<int, int, PointerPicture> make, TimeProvider time)
    {
        (_look, _make, _time) = (look, make, time);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        _timer.Tick += (_, _) => Follow();
    }

    /// <summary>Where it shows the pointer now, or null when it shows none.</summary>
    internal System.Drawing.Point? At => _at;

    /// <summary>Shows the pointer over <paramref name="game"/> on this thread until that window is gone.</summary>
    public static void Run(nint game, Data.InterfaceArt? art, TimeProvider time)
    {
        _ = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        using var window = new PointerWindow(() => UserPointer.Look(game), (height, dpi) => PointerPicture.Of(art?.Of(PointerPicture.Gauntlet), height, dpi), time);
        using var gone = new System.Windows.Forms.Timer { Interval = 1000 };
        gone.Tick += (_, _) =>
        {
            if (!IsWindow(game))
                Application.ExitThread();
        };
        gone.Start();
        Application.Run(window);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Layered, click-through, never activated, no taskbar button, above all: it is only there when the game is on top.
            p.ExStyle |= 0x80000 | 0x20 | 0x8000000 | 0x80 | 0x8;
            return p;
        }
    }

    // (Windows Forms never shows it: it comes and goes with the pointer, without the focus.)
    protected override void SetVisibleCore(bool value)
    {
        if (!IsHandleCreated)
            CreateHandle();
        base.SetVisibleCore(false);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // The mouse's moves wherever the focus is (RIDEV_INPUTSINK), only to be told of them.
        _ = RegisterRawInputDevices([new RawDevice { Page = 1, Usage = 2, Flags = 0x100, Window = Handle }], 1, Marshal.SizeOf<RawDevice>());
        _timer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WmInput)
            return;
        // (A quick mouse tells of 1000 moves a second: those waiting are one.)
        while (PeekMessage(out var more, Handle, WmInput, WmInput, 1))
            _ = DefWindowProc(more.Window, more.What, more.W, more.L);
        Follow();
    }

    /// <summary>Looks where the pointer is, and goes there.</summary>
    internal void Follow()
    {
        var look = _look();
        var at = _show.Where(look, _time.GetUtcNow().UtcDateTime);
        if (at == _at)
            return;
        if (at is not { } to)
        {
            SetWindowPos(Handle, 0, 0, 0, 0, 0, NoSize | NoMove | NoZOrder | NoActivate | HideIt);
            _at = null;
            return;
        }

        var wanted = (look.Client.Height, GetDpiForWindow(Handle));
        if (_picture is null || _for != wanted)
        {
            _picture?.Dispose();
            _picture = _make(wanted.Height, wanted.Item2);
            _for = wanted;
            PutOn(_picture.Image);
        }

        SetWindowPos(Handle, _at is null ? Topmost : 0, to.X - _picture.Tip.X, to.Y - _picture.Tip.Y, 0, 0, NoSize | NoActivate | (_at is null ? ShowIt : NoZOrder));
        _at = at;
    }

    private void PutOn(Bitmap image)
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bits = image.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memory, bits);
        try
        {
            var extent = new SizeI { Width = image.Width, Height = image.Height };
            var from = new PointI();
            var blend = new Blend { Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, screen, 0, ref extent, memory, ref from, 0, ref blend, 2); // ULW_ALPHA
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bits);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _picture?.Dispose();
        }

        base.Dispose(disposing);
    }

    private const int WmInput = 0xFF;
    private const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10, ShowIt = 0x40, HideIt = 0x80;
    private const nint Topmost = -1, PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointI
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeI
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaitingMessage
    {
        public nint Window;
        public uint What;
        public nint W, L;
        public uint Time;
        public PointI At;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Blend
    {
        public byte Op, Flags, Alpha, Format;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(RawDevice[] devices, int count, int size);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out WaitingMessage message, nint window, uint first, uint last, uint remove);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern nint DefWindowProc(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern int GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, nint at, ref SizeI size, nint hdcSrc, ref PointI from, int key, ref Blend blend, int flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint thing);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint thing);
}
