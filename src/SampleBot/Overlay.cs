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
        catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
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
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        D2Dotnet.Automation.World.DetachedStart.Run(thread.Start);
    }

    internal sealed class OverlayForm : Form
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
            catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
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
            var lines = new[] { Overlay.Quest.Length > 0 ? Overlay.Quest : "starting", Bot.Step + "" + Bot.Why }.Concat(status).Concat(RecentLog()).ToArray();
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
            catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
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
            DrawSkills(g, gold, top + 8);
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
            g.DrawString(Pretty(q.Act), _font, title, 12, 6);
            var left = 12 + (int)g.MeasureString(Pretty(q.Act), _font).Width + 10;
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

        // The chip: the quest, the step in short, life and mana side by side, then the character's facts one to a line
        // (level and area, gold, resistances as four coloured figures), each cut short rather than wrapped.
        private int DrawChip(Graphics g, Color gold, int top)
        {
            const int pad = 12, width = 360;
            var quest = Pretty(_lines.Length > 0 ? _lines[0] : "");
            var step = Short(StepLine);
            var why = WhyLine;
            var status = _lines.Skip(2).Take(_statusCount).ToArray();
            var facts = status.Where(l => !l.StartsWith("skill|") && !l.StartsWith("res|") && !l.StartsWith("stats|")).ToArray();
            var stats = status.FirstOrDefault(l => l.StartsWith("stats|"))?.Split('|').Skip(1).Select(v => int.TryParse(v, out var n) ? n : 0).ToArray();
            var resists = status.FirstOrDefault(l => l.StartsWith("res|"))?.Split('|').Skip(1).ToArray();
            var height = pad + 24 + 22 + WhyHeight + (_vitals is null ? 0 : 24) + facts.Length * 19 + (resists is null ? 0 : 22) + (stats is { Length: 10 } ? 22 + (stats[8] + stats[9] > 0 ? 19 : 0) : 0) + pad - 4;
            // (Right of the mercenary's portrait, which the game draws in the top left corner.)
            var box = new Rectangle(80, top, width, height);
            Panel(g, box, gold);
            using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            var y = top + pad - 2;
            var inner = width - 2 * pad;
            using (var brush = new SolidBrush(gold))
                g.DrawString(quest, _title, brush, new RectangleF(box.X + pad, y, inner, 24), format);
            y += 24;
            g.DrawString(step, _font, Brushes.WhiteSmoke, new RectangleF(box.X + pad, y, inner, 22), format);
            y += 22;
            {
                // Why: what she does it for (the reason given for it, and the quest it serves), wrapped over up to three
                // lines, whose room is always kept (the panel does not jump as the reason changes).
                using var whyBrush = new SolidBrush(Color.FromArgb(210, 190, 170, 120));
                using var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord };
                g.DrawString(why.Length > 0 ? "why: " + why : "", _small, whyBrush, new RectangleF(box.X + pad, y - 2, inner, WhyHeight), wrap);
                y += WhyHeight;
            }
            if (_vitals is { } v)
            {
                var half = (inner - 10) / 2;
                Bar(g, box.X + pad, y + 4, half, 13, v.Life, Color.FromArgb(225, 176, 40, 40), "Life");
                Bar(g, box.X + pad + half + 10, y + 4, half, 13, v.Mana, Color.FromArgb(225, 52, 82, 200), "Mana");
                y += 24;
            }

            using var blue = new SolidBrush(Color.FromArgb(200, 205, 240));
            foreach (var fact in facts)
            {
                g.DrawString(Pretty(fact), _small, blue, new RectangleF(box.X + pad, y, inner, 19), format);
                y += 19;
            }

            if (stats is { Length: 10 })
            {
                // Strength, dexterity, vitality, energy as the character screen has them (gear counted), what gear adds in
                // green; then any points not spent yet.
                string[] names = ["Str", "Dex", "Vit", "Ene"];
                var x = box.X + pad + 0f;
                using var label = new SolidBrush(Color.FromArgb(225, 215, 190));
                using var added = new SolidBrush(Color.FromArgb(120, 220, 100));
                for (var i = 0; i < 4; i++)
                {
                    var (all, basic) = (stats[2 * i], stats[2 * i + 1]);
                    var text = $"{names[i]} {all}";
                    g.DrawString(text, _small, label, x, y);
                    var w = g.MeasureString(text, _small).Width;
                    if (all > basic)
                    {
                        var plus = $"+{all - basic}";
                        g.DrawString(plus, _small, added, x + w - 4, y);
                        w += g.MeasureString(plus, _small).Width - 4;
                    }

                    x += Math.Max(82, w + 6);
                }

                y += 22;
                if (stats[8] + stats[9] > 0)
                {
                    using var gold2 = new SolidBrush(gold);
                    g.DrawString($"Unspent: {stats[8]} stat, {stats[9]} skill points", _small, gold2, box.X + pad, y);
                    y += 19;
                }
            }

            if (resists is { Length: 4 })
            {
                // Fire, cold, lightning, poison: each in its colour, red when below 0 (Nightmare and Hell take them down).
                Color[] colours = [Color.FromArgb(240, 130, 70), Color.FromArgb(120, 190, 255), Color.FromArgb(250, 225, 90), Color.FromArgb(120, 220, 100)];
                string[] names = ["Fire", "Cold", "Light", "Poison"];
                using var label = new SolidBrush(Color.FromArgb(160, 150, 130));
                g.DrawString("Resist", _small, label, box.X + pad, y);
                var x = box.X + pad + 62f;
                for (var i = 0; i < 4; i++)
                {
                    var value = int.TryParse(resists[i], out var r) ? r : 0;
                    using var ink = new SolidBrush(value < 0 ? Color.FromArgb(255, 90, 80) : colours[i]);
                    var text = $"{names[i]} {value}";
                    g.DrawString(text, _small, ink, x, y);
                    x += Math.Max(68, g.MeasureString(text, _small).Width + 8);
                }
            }

            return box.Bottom;
        }

        // The skill card in the top right corner: her class's skills with points, by tree (a heading each), every skill's level as
        // a bar of 20 and its figure (past 20 with bonuses, the bar full and the figure gold).
        private void DrawSkills(Graphics g, Color gold, int top)
        {
            var skills = _lines.Skip(2).Take(_statusCount).Where(l => l.StartsWith("skill|")).Select(l => l.Split('|'))
                .Where(p => p.Length is 4 or 5 && int.TryParse(p[1], out _) && int.TryParse(p[3], out _))
                .Select(p => (Page: int.Parse(p[1]), Name: Pretty(p[2]), Level: int.Parse(p[3]), Tree: p.Length > 4 ? p[4] : "")).ToList();
            if (skills.Count == 0)
                return;
            const int pad = 12, width = 360, row = 18, heading = 22;
            var trees = skills.GroupBy(s => (s.Page, s.Tree)).ToList();
            var height = pad + 22 + trees.Count * heading + skills.Count * row + pad - 4;
            var box = new Rectangle(ClientSize.Width - width - 12, top, width, height);
            Panel(g, box, gold);
            using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            var y = top + pad - 2f;
            using (var brush = new SolidBrush(gold))
                g.DrawString($"Skills · {skills.Sum(s => s.Level)} levels", _title, brush, box.X + pad, y);
            y += 22;
            using var nameInk = new SolidBrush(Color.FromArgb(235, 230, 215));
            using var dim = new SolidBrush(Color.FromArgb(55, 255, 255, 255));
            foreach (var tree in trees)
            {
                var (treeName, colour) = Tree(_class, tree.Key.Page, tree.Key.Tree);
                using (var dot = new SolidBrush(colour))
                {
                    g.FillEllipse(dot, box.X + pad, y + 7, 7, 7);
                    g.DrawString(treeName, _small, dot, box.X + pad + 12, y + 1);
                }

                using (var rule = new Pen(Color.FromArgb(60, colour), 1f))
                    g.DrawLine(rule, box.X + pad + 12 + g.MeasureString(treeName, _small).Width + 4, y + 11, box.Right - pad, y + 11);
                y += heading;
                foreach (var (_, name, level, _) in tree)
                {
                    const int nameWidth = 150, figure = 30;
                    g.DrawString(name, _small, nameInk, new RectangleF(box.X + pad + 12, y, nameWidth - 12, row), format);
                    // Twenty segments, filled to the level.
                    var barX = box.X + pad + nameWidth;
                    var barWidth = width - 2 * pad - nameWidth - figure;
                    var segment = (barWidth - 19 * 2) / 20f;
                    using var fill = new SolidBrush(Color.FromArgb(level > 20 ? 240 : 210, colour));
                    for (var i = 0; i < 20; i++)
                        g.FillRectangle(i < level ? fill : dim, barX + i * (segment + 2), y + 6, segment, 7);
                    using var ink = new SolidBrush(level >= 20 ? gold : Color.WhiteSmoke);
                    var text = level.ToString();
                    g.DrawString(text, _small, ink, box.Right - pad - g.MeasureString(text, _small).Width + 4, y);
                    y += row;
                }
            }
        }

        // A tree's name and colour: the sorceress's by skilldesc SkillPage (1 fire, 2 lightning, 3 cold); other classes
        // by number, in gold. (Stage 42 of docs/architecture.md: the name the game's for every class, given with the line
        // (charstats' StrSkillTab: "Poison and Bone", "Offensive Auras"), the sorceress's colours kept; by number only
        // when the game's tables have none.)
        private static (string Name, Color Colour) Tree(string characterClass, int page, string name) => (characterClass, page) switch
        {
            ("Sorceress", 1) => (name is { Length: > 0 } ? name : "Fire", Color.FromArgb(240, 120, 60)),
            ("Sorceress", 2) => (name is { Length: > 0 } ? name : "Lightning", Color.FromArgb(250, 220, 90)),
            ("Sorceress", 3) => (name is { Length: > 0 } ? name : "Cold", Color.FromArgb(110, 185, 255)),
            _ => (name is { Length: > 0 } ? name : $"Tree {page}", Color.FromArgb(224, 184, 90)),
        };

        // The class, from the status's first line ("Level 54 Sorceress · ...").
        private string _class => _lines.Skip(2).Take(_statusCount).FirstOrDefault() is { } first
            && System.Text.RegularExpressions.Regex.Match(first, @"^Level \d+ (\w+)") is { Success: true } m ? m.Groups[1].Value : "";

        // A dark panel with a thin gold edge and a brighter top line.
        private static void Panel(Graphics g, Rectangle box, Color gold)
        {
            using var back = new System.Drawing.Drawing2D.LinearGradientBrush(box, Color.FromArgb(170, 16, 13, 10), Color.FromArgb(135, 8, 7, 6), 90f);
            using var border = new Pen(Color.FromArgb(120, 150, 120, 70));
            using var crest = new Pen(Color.FromArgb(200, gold), 2f);
            g.FillRectangle(back, box);
            g.DrawRectangle(border, box);
            g.DrawLine(crest, box.X + 1, box.Y + 1, box.Right - 1, box.Y + 1);
        }

        // Names as words: "Act3KhalimsWill" -> "Act 3 Khalims Will", "FlayerJungle" -> "Flayer Jungle", "Act3" -> "Act 3".
        private static string Pretty(string text) =>
            System.Text.RegularExpressions.Regex.Replace(text, @"(?<=[a-z])(?=[A-Z0-9])|(?<=[0-9])(?=[A-Z])", " ");

        // An event's text with the game's names as words, their trailing number dropped: "Killed CouncilMember2" ->
        // "Killed Council Member", "Picked up GreaterHealingPotion" -> "Picked up Greater Healing Potion".
        internal static string Words(string text) =>
            Pretty(DropNameNumbers(text));

        // A name's trailing number that is the game's, not the player's: "Meshif2" -> "Meshif", "CouncilMember2" ->
        // "CouncilMember". An area's number is the player's (the floor she is on: "PitLevel1", "TowerCellarLevel4",
        // "TalRashasTomb3"), so an area's name keeps it.
        private static string DropNameNumbers(string text) =>
            System.Text.RegularExpressions.Regex.Replace(text, @"\b([A-Za-z]\w*?[a-z])\d\b",
                m => Enum.TryParse<D2Dotnet.AreaId>(m.Value, out _) ? m.Value : m.Groups[1].Value);

        // What she does, in a few words: "walking to Point { X = 1, Y = 2 } (picking up) (picking up Gold)" -> "Picking up Gold".
        // Three lines of the small font.
        private int WhyHeight => (int)Math.Ceiling(_small.GetHeight() * 3) + 2;

        private string StepLine => (_lines.Length > 1 ? _lines[1] : "").Split('')[0];

        private string WhyLine => (_lines.Length > 1 ? _lines[1] : "").Split('') is { Length: > 1 } parts ? parts[1] : "";

        internal static string Short(string step)
        {
            var parts = System.Text.RegularExpressions.Regex.Matches(step, @"\(([^()]*)\)").Select(m => m.Groups[1].Value)
                // (Not the click's coordinates, "(686, 449)" inside "(input at (...))", nor the walk's own details.)
                .Where(p => !p.StartsWith("input at") && !p.StartsWith("moving to") && !p.Contains("steps left")
                            && !System.Text.RegularExpressions.Regex.IsMatch(p, @"^[\d\s,.-]*$")).ToList();
            var head = System.Text.RegularExpressions.Regex.Replace(step, @"\s*\(.*$", "");
            // What she does and what for together ("Walking to Akara: finding the path"), in a player's words: no
            // coordinates, no unit ids, names spaced out ("RogueEncampment" -> "Rogue Encampment", "Meshif2" -> "Meshif").
            var text = parts.Count > 0 && head.Length > 0 && !parts[^1].StartsWith(head, StringComparison.OrdinalIgnoreCase)
                ? $"{head}: {parts[^1]}"
                : parts.Count > 0 ? parts[^1] : head;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s*\bat Point \{[^}]*\}", "");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"Point \{[^}]*\}", "a spot");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s\d{4,}\b", "");
            // (The id of the unit she fights, "fighting DevilkinShaman 284": an offline game numbers its units from 1,
            // so it is short.)
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<=\bfighting [A-Za-z]\w*)\s\d+\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            text = DropNameNumbers(text);
            text = Pretty(text);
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
            var intent = Short(StepLine);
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
                g.DrawString(Words(text), _small, ink, new RectangleF(12 + pad + 14, y, width - 70, row), format);
                var seconds = (int)(DateTime.UtcNow - at).TotalSeconds;
                g.DrawString(seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m", _small, ago, 12 + width - 34, y);
            }
        }

        // A bar filled to the percent, its label and percent on it.
        private void Bar(Graphics g, int x, int y, int width, int height, int percent, Color fill, string label)
        {
            using var empty = new SolidBrush(Color.FromArgb(150, 30, 26, 22));
            using var full = new SolidBrush(fill);
            using var edge = new Pen(Color.FromArgb(90, 200, 170, 110));
            g.FillRectangle(empty, x, y, width, height);
            g.FillRectangle(full, x, y, width * Math.Clamp(percent, 0, 100) / 100, height);
            g.DrawRectangle(edge, x, y, width, height);
            using var text = new SolidBrush(Color.FromArgb(240, 245, 238, 220));
            using var font = new Font(_small.FontFamily, 8f);
            g.DrawString(label, font, text, x + 4, y);
            var percentText = $"{percent}%";
            g.DrawString(percentText, font, text, x + width - g.MeasureString(percentText, font).Width - 3, y);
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
