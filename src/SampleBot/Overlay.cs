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

    /// <summary>
    /// The teleport path she follows now, as points in the overlay's pixels: where she stands, then each landing; null or
    /// empty when there is none. Drawn as violet lines from landing to landing.
    /// </summary>
    public static Func<IReadOnlyList<(int X, int Y)>?>? Teleports { get; set; }

    /// <summary>Where she stands, in the overlay's pixels (for the halo round her).</summary>
    public static Func<(int X, int Y)?>? Me { get; set; }

    /// <summary>The monsters near her, in the overlay's pixels (marked on the game).</summary>
    public static Func<IReadOnlyList<(int X, int Y)>?>? Enemies { get; set; }

    /// <summary>The act she is in and its quests in order, done or not (the strip along the top).</summary>
    public static Func<(string Act, bool[] Done)?>? ActQuests { get; set; }

    // The last events worth a glance (kills, loot, potions, travel, trouble), newest last, with their kind's colour.
    private static readonly Queue<(DateTime At, string Text, Color Color)> Events = new();

    // A logged line as an event: its kind (by colour) and a short text, or null for the rest of the log.
    private static (string Text, Color Color)? AsEvent(string line)
    {
        if (line.Contains(": killed after"))
            return (line[..line.IndexOf(':')] is var who ? $"Killed {System.Text.RegularExpressions.Regex.Replace(who, @"\s\d+$", "")}" : line, Color.FromArgb(230, 90, 60));
        if (line.StartsWith("Picked up ") && !line.StartsWith("Picked up Gold"))
            return (line.TrimEnd('.'), Color.FromArgb(224, 184, 90));
        if (line.StartsWith("Sold "))
            return (line.Replace(" for ", ": ").TrimEnd('.'), Color.FromArgb(224, 184, 90));
        if (line.StartsWith("Opening a "))
            return ("Chest opened", Color.FromArgb(224, 184, 90));
        if (line.Contains("drinking"))
            return (line[(line.IndexOf("drinking", StringComparison.Ordinal))..].TrimEnd('.') is var d ? $"Potion: {d}" : line, Color.FromArgb(196, 60, 60));
        if (line.StartsWith("Teleported "))
            return (line.IndexOf(" on the way", StringComparison.Ordinal) is > 0 and var end ? line[..end] : line, Color.FromArgb(127, 209, 193));
        if (line.StartsWith("Died") || line.Contains("Leaving the game") || line.StartsWith("Unexpected"))
            return (line.Length > 60 ? line[..60] + "…" : line, Color.White);
        if (line.StartsWith("Bound ") || line.StartsWith("Identified ") || line.StartsWith("Stashed "))
            return (line.TrimEnd('.'), Color.FromArgb(160, 180, 230));
        return null;
    }

    // The last frame drawn (premultiplied BGRA), for screenshots: the game's own capture leaves the overlay out.
    private static (int Width, int Height, byte[] Pixels)? _frame;
    private static readonly object FrameLock = new();

    /// <summary>The overlay's last frame (premultiplied BGRA, its own size), or null before the first.</summary>
    public static (int Width, int Height, byte[] Pixels)? Frame()
    {
        lock (FrameLock)
            return _frame;
    }

    private static (DateTime At, string Text, Color Color)[] RecentEvents()
    {
        lock (Events)
            return [.. Events];
    }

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

        if (AsEvent(line) is { } happened)
        {
            lock (Events)
            {
                Events.Enqueue((DateTime.UtcNow, happened.Text, happened.Color));
                while (Events.Count > 5)
                    Events.Dequeue();
            }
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
            IReadOnlyList<(int X, int Y)> route = [], enemies = [], teleports = [];
            (int Life, int Mana)? vitals = null;
            (int X, int Y)? me = null;
            (string Act, bool[] Done)? quests = null;
            try
            {
                route = Overlay.Route?.Invoke() ?? [];
                teleports = Overlay.Teleports?.Invoke() ?? [];
                vitals = Overlay.Vitals?.Invoke();
                me = Overlay.Me?.Invoke();
                enemies = Overlay.Enemies?.Invoke() ?? [];
                quests = Overlay.ActQuests?.Invoke();
            }
            catch (Exception)
            {
                // (A read while the game loads: none this time.)
            }

            var events = RecentEvents();
            var signature = $"{quests?.Act}{string.Concat(quests?.Done.Select(d => d ? '1' : '0') ?? [])}{events.LastOrDefault().At.Ticks}{events.Length}{(int)(DateTime.UtcNow - events.FirstOrDefault().At).TotalSeconds}";
            if (moved || !lines.SequenceEqual(_lines) || !route.SequenceEqual(_route) || !teleports.SequenceEqual(_teleports) || vitals != _vitals || me != _me
                || !enemies.SequenceEqual(_enemies) || signature != _signature)
            {
                (_lines, _route, _teleports, _vitals, _me, _enemies, _quests, _events, _signature) = (lines, route, teleports, vitals, me, enemies, quests, events, signature);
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
        private IReadOnlyList<(int X, int Y)> _route = [], _enemies = [], _teleports = [];
        private (int X, int Y)? _me;
        private (string Act, bool[] Done)? _quests;
        private (DateTime At, string Text, Color Color)[] _events = [];
        private string _signature = "";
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

            // A copy for screenshots, at most twice a second (a copy costs a few milliseconds).
            if (DateTime.UtcNow - _frameCopied > TimeSpan.FromMilliseconds(500))
            {
                _frameCopied = DateTime.UtcNow;
                var data = _surface!.LockBits(new Rectangle(0, 0, size.Width, size.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                var copy = new byte[size.Width * size.Height * 4];
                Marshal.Copy(data.Scan0, copy, 0, copy.Length);
                _surface.UnlockBits(data);
                lock (FrameLock)
                    _frame = (size.Width, size.Height, copy);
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

        private DateTime _frameCopied;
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

        // The combined design (proposals A, B and C): a quest strip along the top, a small chip under it (the quest, the
        // step, life and mana, the status), a halo round her (life and mana arcs, what she does now above her head),
        // the monsters near her marked, the last events at the bottom left, and the path as a trail of rings.
        private void Draw(Graphics g)
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var gold = Color.FromArgb(224, 184, 90);
            DrawRoute(g);
            DrawTeleports(g);
            DrawEnemies(g);
            DrawHalo(g);
            var top = DrawStrip(g, gold);
            DrawChip(g, gold, top + 8);
            DrawEvents(g);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }

        // The act's quests as segments along the top: done green, the next one gold, the rest dim.
        private int DrawStrip(Graphics g, Color gold)
        {
            if (_quests is not { } q || q.Done.Length == 0)
                return 8;
            var width = ClientSize.Width;
            using var shade = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, width, 30), Color.FromArgb(120, 10, 8, 6), Color.FromArgb(0, 10, 8, 6), 90f);
            g.FillRectangle(shade, 0, 0, width, 30);
            using var title = new SolidBrush(gold);
            g.DrawString(q.Act, _font, title, 12, 6);
            var left = 12 + (int)g.MeasureString(q.Act, _font).Width + 10;
            var right = width - 12;
            var segment = (right - left - 6 * (q.Done.Length - 1)) / q.Done.Length;
            var next = Array.IndexOf(q.Done, false);
            for (var i = 0; i < q.Done.Length; i++)
            {
                var color = q.Done[i] ? Color.FromArgb(200, 111, 174, 111) : i == next ? Color.FromArgb(220, gold) : Color.FromArgb(70, 255, 255, 255);
                using var fill = new SolidBrush(color);
                g.FillRectangle(fill, left + i * (segment + 6), 13, segment, 5);
            }

            return 30;
        }

        // The chip: the quest, the step in short, life and mana side by side, the status line.
        private void DrawChip(Graphics g, Color gold, int top)
        {
            const int pad = 10, width = 340;
            var quest = _lines.Length > 0 ? _lines[0] : "";
            var step = Short(_lines.Length > 1 ? _lines[1] : "");
            var status = _statusCount > 0 && _lines.Length > 2 ? _lines[2] : "";
            var height = pad + 22 + 20 + (_vitals is null ? 0 : 26) + (status.Length > 0 ? 18 : 0) + pad;
            // (Right of the mercenary's portrait, which the game draws in the top left corner.)
            var box = new Rectangle(80, top, width, height);
            using var back = new SolidBrush(Color.FromArgb(105, 12, 10, 8));
            using var border = new Pen(Color.FromArgb(110, 140, 115, 70));
            g.FillRectangle(back, box);
            g.DrawRectangle(border, box);
            using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            var y = top + pad;
            using (var brush = new SolidBrush(gold))
                g.DrawString(quest, _title, brush, new RectangleF(box.X + pad, y, width - 2 * pad, 22), format);
            y += 22;
            g.DrawString(step, _font, Brushes.WhiteSmoke, new RectangleF(box.X + pad, y, width - 2 * pad, 20), format);
            y += 20;
            if (_vitals is { } v)
            {
                var half = (width - 2 * pad - 10) / 2;
                Bar(g, box.X + pad, y + 6, half, 8, v.Life, Color.FromArgb(220, 196, 60, 60));
                Bar(g, box.X + pad + half + 10, y + 6, half, 8, v.Mana, Color.FromArgb(220, 74, 100, 216));
                y += 26;
            }

            if (status.Length > 0)
            {
                using var blue = new SolidBrush(Color.FromArgb(170, 185, 230));
                g.DrawString(status, _small, blue, new RectangleF(box.X + pad, y, width - 2 * pad, 18), format);
            }
        }

        // What she does, in a few words: "walking to Point { X = 1, Y = 2 } (picking up) (picking up Gold)" -> "Picking up Gold".
        private static string Short(string step)
        {
            var parts = System.Text.RegularExpressions.Regex.Matches(step, @"\(([^()]*)\)").Select(m => m.Groups[1].Value)
                // (Not the click's coordinates, "(686, 449)" inside "(input at (...))", nor the walk's own details.)
                .Where(p => !p.StartsWith("input at") && !p.StartsWith("moving to") && !p.Contains("steps left")
                            && !System.Text.RegularExpressions.Regex.IsMatch(p, @"^[\d\s,.-]*$")).ToList();
            var head = System.Text.RegularExpressions.Regex.Replace(step, @"\s*\(.*$", "");
            head = System.Text.RegularExpressions.Regex.Replace(head, @" to Point \{[^}]*\}", "");
            head = System.Text.RegularExpressions.Regex.Replace(head, @"\s\d+$", "");
            var text = parts.Count > 0 ? parts[^1] : head;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"Point \{[^}]*\}", "a spot");
            return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
        }

        // Round her: life (left) and mana (right) as arcs, and what she does now above her head.
        private void DrawHalo(Graphics g)
        {
            if (_me is not { } me || _vitals is not { } v)
                return;
            const int r = 46;
            var rect = new Rectangle(me.X - r, me.Y - r - 30, 2 * r, 2 * r);
            using var track = new Pen(Color.FromArgb(50, 255, 255, 255), 4f);
            using var life = new Pen(Color.FromArgb(220, 196, 60, 60), 4f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            using var mana = new Pen(Color.FromArgb(220, 74, 100, 216), 4f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            // Two arcs of 140 degrees from the bottom up: life on her left, mana on her right.
            g.DrawArc(track, rect, 110, 140);
            g.DrawArc(track, rect, 290, 140);
            if (v.Life > 0)
                g.DrawArc(life, rect, 110, 140f * Math.Clamp(v.Life, 0, 100) / 100);
            if (v.Mana > 0)
                g.DrawArc(mana, rect, 70, -140f * Math.Clamp(v.Mana, 0, 100) / 100);
            var intent = Short(_lines.Length > 1 ? _lines[1] : "");
            if (intent.Length == 0)
                return;
            var size = g.MeasureString(intent, _small);
            var at = new PointF(me.X - size.Width / 2, rect.Top - size.Height - 4);
            using var back = new SolidBrush(Color.FromArgb(110, 12, 10, 8));
            g.FillRectangle(back, at.X - 6, at.Y - 1, size.Width + 12, size.Height + 2);
            g.DrawString(intent, _small, Brushes.White, at);
        }

        // The monsters near her: a small red ring on each.
        private void DrawEnemies(Graphics g)
        {
            using var mark = new Pen(Color.FromArgb(200, 230, 90, 60), 2f);
            foreach (var (x, y) in _enemies)
                g.DrawEllipse(mark, x - 7, y - 4, 14, 8);
        }

        // The last few events, newest at the bottom, each with its kind's dot and how long ago.
        private void DrawEvents(Graphics g)
        {
            var events = _events.Where(e => DateTime.UtcNow - e.At < TimeSpan.FromMinutes(2)).ToArray();
            if (events.Length == 0)
                return;
            const int width = 320, row = 18, pad = 8;
            var height = events.Length * row + 2 * pad;
            var top = (int)(ClientSize.Height * 0.78) - height;
            using var back = new SolidBrush(Color.FromArgb(95, 12, 10, 8));
            g.FillRectangle(back, 12, top, width, height);
            using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            using var ago = new SolidBrush(Color.FromArgb(150, 145, 130));
            for (var i = 0; i < events.Length; i++)
            {
                var (at, text, color) = events[i];
                var y = top + pad + i * row;
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, 12 + pad, y + 5, 8, 8);
                using var ink = new SolidBrush(Color.FromArgb(235, color.R / 2 + 120, color.G / 2 + 120, color.B / 2 + 120));
                g.DrawString(text, _small, ink, new RectangleF(12 + pad + 14, y, width - 70, row), format);
                var seconds = (int)(DateTime.UtcNow - at).TotalSeconds;
                g.DrawString(seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m", _small, ago, 12 + width - 34, y);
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

        // The teleport path: violet lines from her through each landing, a diamond at each, the last one larger.
        private void DrawTeleports(Graphics g)
        {
            if (_teleports.Count < 2)
                return;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var line = new Pen(Color.FromArgb(200, 170, 120, 255), 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            using var mark = new Pen(Color.FromArgb(235, 200, 160, 255), 2.5f);
            for (var i = 1; i < _teleports.Count; i++)
            {
                var (ax, ay) = _teleports[i - 1];
                var (bx, by) = _teleports[i];
                g.DrawLine(line, ax, ay, bx, by);
                var r = i == _teleports.Count - 1 ? 9 : 6;
                g.DrawPolygon(mark, [new System.Drawing.Point(bx, by - r), new System.Drawing.Point(bx + r, by), new System.Drawing.Point(bx, by + r), new System.Drawing.Point(bx - r, by)]);
            }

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
