using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// Text over the game showing what the bot does, where it goes and why: a borderless window owned by the game's (so it
/// stays just above the game, not above other windows), click-through and never focused (the player keeps the mouse and
/// the game can stay in the background), moved over the game's client area four times a second. It is a window of its
/// own over the game, not drawn by the game: screenshots of the game (PrintWindow) do not show it.
/// </summary>
internal static class Overlay
{
    /// <summary>Why: the quest (or errand) the bot is on.</summary>
    public static string Quest { get; set; } = "";

    // The last lines logged (screenshot lines left out), newest last.
    private static readonly Queue<string> Recent = new();
    private const int RecentLines = 4;

    /// <summary>Life and mana (percent), read when the overlay asks: drawn as bars.</summary>
    public static Func<(int Life, int Mana)?>? Vitals { get; set; }

    /// <summary>
    /// The path the bot walks now, as points in the overlay's pixels (the client area's), the destination last; null or
    /// empty when there is none. Drawn as a ring every few steps and an X at its end.
    /// </summary>
    public static Func<IReadOnlyList<(int X, int Y)>?>? Route { get; set; }

    /// <summary>The character's state (gold, level, stats, skills) as lines, read when the overlay asks (every second).</summary>
    public static Func<string[]>? Status { get; set; }

    private static string[] _status = [];
    private static DateTime _statusRead = DateTime.MinValue;

    private static string[] StatusLines()
    {
        if (Status is null || DateTime.UtcNow - _statusRead < TimeSpan.FromSeconds(1))
            return _status;
        _statusRead = DateTime.UtcNow;
        try
        {
            _status = Status();
        }
        catch (Exception)
        {
            // (A read while the game loads; the last lines stay.)
        }

        return _status;
    }

    /// <summary>The last line logged.</summary>
    public static string LastLog
    {
        get
        {
            lock (Recent)
                return Recent.LastOrDefault() ?? "";
        }
    }

    /// <summary>Adds a logged line to the overlay's log.</summary>
    public static void Add(string line)
    {
        lock (Recent)
        {
            Recent.Enqueue($"{DateTime.Now:HH:mm:ss}  {line}");
            while (Recent.Count > RecentLines)
                Recent.Dequeue();
        }
    }

    private static string[] RecentLog()
    {
        lock (Recent)
            return [.. Recent];
    }

    /// <summary>
    /// Shows the overlay over the game window (on a thread of its own), in the game's own fonts when given: the text
    /// font (Formal436BT, data/hd/ui/fonts/formal436bt.ttf) and the title font (Exocet, exocetblizzardot-medium.otf).
    /// </summary>
    public static void Start(nint game, byte[]? textFont = null, byte[]? titleFont = null)
    {
        var thread = new Thread(() =>
        {
            Application.EnableVisualStyles();
            Application.Run(new OverlayForm(game, textFont, titleFont));
        }) { IsBackground = true, Name = "Overlay" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private sealed class OverlayForm : Form
    {
        private static readonly Color Key = Color.FromArgb(1, 0, 1);
        private readonly nint _game;
        // About 30 frames a second: the trail moves with her (at 4 a second it lagged behind every step).
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
        private readonly System.Drawing.Text.PrivateFontCollection _fonts = new();
        private readonly Font _title;
        private readonly Font _font;
        private readonly Font _small;
        private string[] _lines = [];
        private int _statusCount;

        public OverlayForm(nint game, byte[]? textFont, byte[]? titleFont)
        {
            _game = game;
            var text = LoadFont(textFont);
            var title = LoadFont(titleFont) ?? text;
            _title = title is null ? new Font("Georgia", 11f, FontStyle.Bold) : new Font(title, 12f, FontStyle.Regular);
            _font = text is null ? new Font("Georgia", 10f) : new Font(text, 11f, FontStyle.Regular);
            _small = text is null ? new Font("Georgia", 9f) : new Font(text, 9.5f, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // (No colour key: the window's pixels are given with their own alpha, see Render.)
            BackColor = Key;
            DoubleBuffered = true;
            _timer.Tick += (_, _) => Follow();
            _timer.Start();
        }

        // A font from the game's files (kept in memory for as long as the overlay lives); null when it does not load
        // (an OpenType font with PostScript outlines does not: Exocet).
        private FontFamily? LoadFont(byte[]? bytes)
        {
            if (bytes is not { Length: > 0 })
                return null;
            var before = _fonts.Families.Length;
            var memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            try
            {
                _fonts.AddMemoryFont(memory, bytes.Length);
            }
            catch (Exception)
            {
                return null;
            }

            return _fonts.Families.Length > before ? _fonts.Families[^1] : null;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                // Layered, click-through, never activated, no taskbar button.
                p.ExStyle |= WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Owned by the game window: kept just above it in the z-order, hidden with it.
            SetWindowLongPtr(Handle, GwlpHwndParent, _game);
        }

        private void Follow()
        {
            if (!IsWindow(_game))
            {
                Close();
                return;
            }

            if (IsIconic(_game))
            {
                if (Visible)
                    Hide();
                return;
            }

            GetClientRect(_game, out var rect);
            var origin = new PointI();
            ClientToScreen(_game, ref origin);
            var bounds = new Rectangle(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
            var moved = Bounds != bounds;
            if (moved)
                Bounds = bounds;
            if (!Visible)
                Show();
            Layer();

            var status = StatusLines();
            _statusCount = status.Length;
            var lines = new[] { Overlay.Quest.Length > 0 ? Overlay.Quest : "starting", Bot.Step }.Concat(status).Concat(RecentLog()).ToArray();
            IReadOnlyList<(int X, int Y)> route = [];
            (int Life, int Mana)? vitals = null;
            try
            {
                route = Overlay.Route?.Invoke() ?? [];
                vitals = Overlay.Vitals?.Invoke();
            }
            catch (Exception)
            {
                // (A read while the game loads: none this time.)
            }

            if (moved || !lines.SequenceEqual(_lines) || !route.SequenceEqual(_route) || vitals != _vitals)
            {
                (_lines, _route, _vitals) = (lines, route, vitals);
                Render();
            }
        }

        // One with the game in the z-order: topmost while the game has the focus (focused, the game covered its owned
        // overlay), else just above the game window (under whatever covers the game).
        private void Layer()
        {
            var focused = GetForegroundWindow() == _game;
            if (focused)
            {
                if (!_topmost)
                {
                    SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                    _topmost = true;
                }

                return;
            }

            if (_topmost)
            {
                SetWindowPos(Handle, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                _topmost = false;
            }

            // Just above the game: under the window that is above the game (the topmost of the screen when none is).
            var above = GetWindow(_game, GwHwndPrev);
            if (above != Handle)
                SetWindowPos(Handle, above == 0 ? HwndTop : above, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }

        private bool _topmost;
        private IReadOnlyList<(int X, int Y)> _route = [];
        private (int Life, int Mana)? _vitals;

        // The picture with its own alpha (the box partly see-through, the text solid), given to the layered window
        // whole: a colour key only makes pixels fully clear or fully solid.
        private void Render()
        {
            var size = ClientSize;
            if (size.Width <= 0 || size.Height <= 0)
                return;
            // One DIB section of the window's size, drawn into in place (a new bitmap and its copy at each of 30 frames
            // a second took most of a core).
            var screen = GetDC(0);
            if (_dib == 0 || _dibSize != size)
            {
                if (_dib != 0)
                {
                    _surface?.Dispose();
                    SelectObject(_memory, _oldObject);
                    DeleteObject(_dib);
                    DeleteDC(_memory);
                }

                var header = new BitmapInfoHeader { Size = 40, Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
                _dib = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
                _memory = CreateCompatibleDC(screen);
                _oldObject = SelectObject(_memory, _dib);
                _surface = new Bitmap(size.Width, size.Height, size.Width * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, bits);
                _dibSize = size;
            }

            using (var g = Graphics.FromImage(_surface!))
            {
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.Clear(Color.Transparent);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                Draw(g);
            }

            var memory = _memory;
            try
            {
                var at = new PointI { X = Left, Y = Top };
                var extent = new SizeI { Width = size.Width, Height = size.Height };
                var from = new PointI();
                var blend = new Blend { Op = 0, Flags = 0, Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
                UpdateLayeredWindow(Handle, screen, ref at, ref extent, memory, ref from, 0, ref blend, 2); // ULW_ALPHA
            }
            finally
            {
                ReleaseDC(0, screen);
            }
        }

        private nint _dib, _memory, _oldObject;
        private Size _dibSize;
        private Bitmap? _surface;

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        }

        [DllImport("gdi32.dll")]
        private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        private struct SizeI
        {
            public int Width, Height;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Blend
        {
            public byte Op, Flags, Alpha, Format;
        }

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, ref PointI pptDst, ref SizeI psize, nint hdcSrc, ref PointI pptSrc, int crKey, ref Blend pblend, int dwFlags);

        [DllImport("user32.dll")]
        private static extern nint GetDC(nint hwnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(nint hwnd, nint hdc);

        [DllImport("gdi32.dll")]
        private static extern nint CreateCompatibleDC(nint hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(nint hdc);

        [DllImport("gdi32.dll")]
        private static extern nint SelectObject(nint hdc, nint obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(nint obj);

        private void Draw(Graphics g)
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            const int pad = 8;
            // Narrow, out of the way of the play (at most 620 pixels, or 45% of the window); a line too long is cut.
            var width = Math.Min((int)(ClientSize.Width * 0.45), 620);
            using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            // The quest in the title font (the game's gold), the step in white, then the log, newest last, in grey.
            Font FontOf(int i) => i == 0 ? _title : i == 1 ? _font : _small;
            // (A long status line, the skills, wraps rather than being cut.)
            using var wrap = new StringFormat();
            StringFormat FormatOf(int i) => i >= 2 && i < 2 + _statusCount ? wrap : format;
            DrawRoute(g);
            var heights = _lines.Select((l, i) => (int)Math.Ceiling(g.MeasureString(l, FontOf(i), width, FormatOf(i)).Height) + (i == 1 || i == 1 + _statusCount ? 4 : 0)).ToArray();
            // Life and mana as two bars under the step, in place of their numbers in text.
            const int barHeight = 9, barGap = 4;
            var bars = _vitals is null ? 0 : 2 * barHeight + 2 * barGap;
            var box = new Rectangle(pad, pad + 40, width + 2 * pad, heights.Sum() + bars + 2 * pad);
            // The box about 40% solid: the game shows through.
            using var back = new SolidBrush(Color.FromArgb(105, 12, 10, 8));
            g.FillRectangle(back, box);
            using var border = new Pen(Color.FromArgb(140, 90, 75, 45));
            g.DrawRectangle(border, box);
            var y = box.Y + pad;
            for (var i = 0; i < _lines.Length; i++)
            {
                if (i == 2 && _vitals is { } v)
                {
                    y += barGap;
                    Bar(g, box.X + pad, y, width, barHeight, v.Life, Color.FromArgb(200, 170, 30, 30));
                    y += barHeight + barGap;
                    Bar(g, box.X + pad, y, width, barHeight, v.Mana, Color.FromArgb(200, 50, 70, 200));
                    y += barHeight + barGap;
                }

                // The quest gold, the step white, the status the game's blue, the log grey.
                var color = i == 0 ? Color.FromArgb(199, 179, 119) : i == 1 ? Color.WhiteSmoke
                    : i < 2 + _statusCount ? Color.FromArgb(120, 140, 230) : Color.FromArgb(150, 150, 150);
                using var brush = new SolidBrush(color);
                g.DrawString(_lines[i], FontOf(i), brush, new RectangleF(box.X + pad, y, width, heights[i]), FormatOf(i));
                y += heights[i];
            }
        }

        // A bar filled to the percent, with the percent on it.
        private void Bar(Graphics g, int x, int y, int width, int height, int percent, Color fill)
        {
            using var empty = new SolidBrush(Color.FromArgb(120, 30, 26, 22));
            using var full = new SolidBrush(fill);
            g.FillRectangle(empty, x, y, width, height);
            g.FillRectangle(full, x, y, width * Math.Clamp(percent, 0, 100) / 100, height);
            using var text = new SolidBrush(Color.FromArgb(230, 235, 225, 200));
            using var font = new Font(_small.FontFamily, 7f);
            g.DrawString($"{percent}%", font, text, x + 3, y - 2);
        }

        // Where she is headed: a small gold ring every third step of the path (three subtiles apart), the destination an
        // X; the rings fade towards the end so the way reads as a trail.
        private void DrawRoute(Graphics g)
        {
            if (_route.Count < 2)
                return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (var i = 3; i < _route.Count - 1; i += 3)
            {
                var alpha = 220 - 120 * i / _route.Count;
                using var ring = new Pen(Color.FromArgb(alpha, 225, 190, 90), 2f);
                g.DrawEllipse(ring, _route[i].X - 5, _route[i].Y - 3, 10, 6);
            }

            var (ex, ey) = _route[^1];
            using var cross = new Pen(Color.FromArgb(235, 240, 200, 80), 3f);
            g.DrawLine(cross, ex - 8, ey - 8, ex + 8, ey + 8);
            g.DrawLine(cross, ex - 8, ey + 8, ex + 8, ey - 8);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }

        private const int WsExLayered = 0x80000, WsExTransparent = 0x20, WsExNoActivate = 0x8000000, WsExToolWindow = 0x80;
        private const int GwlpHwndParent = -8;

        [StructLayout(LayoutKind.Sequential)]
        private struct RectI
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PointI
        {
            public int X, Y;
        }

        [DllImport("user32.dll")]
        private static extern nint SetWindowLongPtr(nint window, int index, nint value);

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern nint GetWindow(nint window, uint command);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

        private const uint GwHwndPrev = 3, SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
        private static readonly nint HwndTop = 0, HwndTopmost = -1, HwndNoTopmost = -2;

        [DllImport("user32.dll")]
        private static extern bool IsWindow(nint window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(nint window);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint window, out RectI rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(nint window, ref PointI point);
    }
}
