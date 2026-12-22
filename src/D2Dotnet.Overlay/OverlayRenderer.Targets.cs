using System.Drawing;
using System.Drawing.Drawing2D;
using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Overlay;

// The lines to their targets (the user's ask of 2026-12-15: "a straight line towards targets it is considering. One towards
// the current target for bolt-like attacks, one for melee attacks, and one for AOE attacks ... with their own icons (also
// from the game) showing the type of skill planned for that target").
public sealed partial class OverlayRenderer
{
    /// <summary>The colour of the line to a target of each kind: bolts pale blue, blows red, blasts orange.</summary>
    public static Color TargetColour(AttackKind kind) => kind switch
    {
        AttackKind.Bolt => Color.FromArgb(220, 150, 210, 255),
        AttackKind.Melee => Color.FromArgb(230, 235, 70, 55),
        _ => Color.FromArgb(225, 255, 150, 40),
    };

    // A straight line from them to each target: a bolt's thin and solid with a point at its end, a blow's thick, a blast's
    // dashed with a ring where it lands; the skill's icon from the game's files at the end, framed in the line's colour.
    private void DrawTargets(Graphics g, OverlayScene scene, float scale)
    {
        if (scene.Targets.Count == 0)
            return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var target in scene.Targets)
        {
            var colour = TargetColour(target.Kind);
            var (from, to) = (new PointF(target.From.X, target.From.Y), new PointF(target.To.X, target.To.Y));
            using var line = new Pen(colour, (target.Kind == AttackKind.Melee ? 4f : 2f) * scale);
            if (target.Kind == AttackKind.Area)
                line.DashStyle = DashStyle.Dash;
            else if (target.Kind == AttackKind.Bolt)
                line.CustomEndCap = new AdjustableArrowCap(4, 5);
            g.DrawLine(line, from, to);
            if (target.Kind == AttackKind.Area)
            {
                using var ring = new Pen(colour, 2f * scale);
                g.DrawEllipse(ring, to.X - 24 * scale, to.Y - 12 * scale, 48 * scale, 24 * scale);
            }

            if (target.Icon is { } icon)
            {
                var side = 30 * scale;
                // (Centred over where the line ends, just above it: beside it, up and right, it read as another target's.)
                var box = new RectangleF(to.X - side / 2, to.Y - side - 14 * scale, side, side * icon.Height / icon.Width);
                g.DrawImage(BitmapOf(icon), box, new RectangleF(0, 0, icon.Width, icon.Height), GraphicsUnit.Pixel);
                using var frame = new Pen(colour, 1.5f * scale);
                g.DrawRectangle(frame, box.X, box.Y, box.Width, box.Height);
            }
        }

        g.SmoothingMode = SmoothingMode.Default;
    }
}
