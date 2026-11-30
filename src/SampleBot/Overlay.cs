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

    /// <summary>The last line logged.</summary>
    public static string LastLog { get; set; } = "";

    /// <summary>Shows the overlay over the game window (on a thread of its own).</summary>
    public static void Start(nint game)
    {
        var thread = new Thread(() =>
        {
            Application.EnableVisualStyles();
            Application.Run(new OverlayForm(game));
        }) { IsBackground = true, Name = "Overlay" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private sealed class OverlayForm : Form
    {
        private static readonly Color Key = Color.FromArgb(1, 0, 1);
        private readonly nint _game;
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
        private readonly Font _font = new("Consolas", 11f, FontStyle.Bold);
        private string[] _lines = [];

        public OverlayForm(nint game)
        {
            _game = game;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Key;
            TransparencyKey = Key;
            DoubleBuffered = true;
            _timer.Tick += (_, _) => Follow();
            _timer.Start();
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
            if (Bounds != bounds)
                Bounds = bounds;
            if (!Visible)
                Show();

            var lines = new[] { $"Quest: {Overlay.Quest}", $"Doing: {Bot.Step}", Overlay.LastLog };
            if (!lines.SequenceEqual(_lines))
            {
                _lines = lines;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            const int pad = 8;
            var width = Math.Min(ClientSize.Width - 2 * pad, 900);
            var heights = _lines.Select(l => (int)Math.Ceiling(g.MeasureString(l, _font, width).Height)).ToArray();
            var box = new Rectangle(pad, pad + 40, width + 2 * pad, heights.Sum() + 2 * pad);
            using var back = new SolidBrush(Color.FromArgb(16, 16, 16));
            g.FillRectangle(back, box);
            var y = box.Y + pad;
            for (var i = 0; i < _lines.Length; i++)
            {
                using var brush = new SolidBrush(i == 0 ? Color.Gold : i == 1 ? Color.White : Color.LightGray);
                g.DrawString(_lines[i], _font, brush, new RectangleF(box.X + pad, y, width, heights[i]));
                y += heights[i];
            }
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
        private static extern bool IsWindow(nint window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(nint window);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint window, out RectI rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(nint window, ref PointI point);
    }
}
