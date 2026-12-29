using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using D2Dotnet.Maps;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>
/// A level's ground as a picture, seen as the game shows it (two wide to one high): the floor dark brown and a little see-through, for the game to show under it, a gold line along its walls, a glow that fades into the dark outside.
/// Made once per level.
/// </summary>
internal sealed class MinimapGround : IDisposable
{
    /// <summary>How many of the picture's pixels a subtile along x moves right (and half as many down).</summary>
    public const int Scale = 3;

    // How far the glow reaches outside the walls, in subtiles.
    private const int Glow = 5;

    private readonly Point _origin;
    private readonly int _height;

    private MinimapGround(Bitmap picture, Bitmap half, Point origin, int height) => (Picture, Half, _origin, _height) = (picture, half, origin, height);

    /// <summary>The picture, see-through where the level has nothing.</summary>
    public Bitmap Picture { get; }

    /// <summary>The picture at half its size, for a map that shows much of the level: its walls stay whole lines.</summary>
    public Bitmap Half { get; }

    /// <summary>Where a world position is on any level's picture, before its corner is taken off: x right, y down.</summary>
    public static PointF Flat(double x, double y) => new((float)((x - y) * Scale), (float)((x + y) * Scale / 2));

    /// <summary>Where the picture's top left corner is, as <see cref="Flat"/> counts.</summary>
    public PointF Corner => new(Flat(_origin.X, _origin.Y + _height).X, Flat(_origin.X, _origin.Y).Y);

    /// <summary>The picture of <paramref name="level"/>, which has a collision map.</summary>
    public static MinimapGround Of(MapLevel level)
    {
        var map = level.Collision!;
        var (width, height) = (map.Width, map.Height);
        var away = Away(map);
        var picture = new Bitmap((width + height) * Scale, (width + height) * Scale / 2, PixelFormat.Format32bppArgb);
        var pixels = new int[picture.Width * picture.Height];
        for (var py = 0; py < picture.Height; py++)
        {
            for (var px = 0; px < picture.Width; px++)
            {
                // (The inverse of Flat, from the picture's corner.)
                var across = (px + 0.5) / Scale - height;
                var down = (py + 0.5) * 2 / Scale;
                var (wx, wy) = ((across + down) / 2, (down - across) / 2);
                var (x, y) = ((int)Math.Floor(wx), (int)Math.Floor(wy));
                if (map.Contains(x, y))
                    pixels[py * picture.Width + px] = Colour(map, away, x, y, wx - x, wy - y);
            }
        }

        var data = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        picture.UnlockBits(data);
        var half = new Bitmap(Math.Max(1, picture.Width / 2), Math.Max(1, picture.Height / 2), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(half))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(picture, new Rectangle(default, half.Size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel);
        }

        return new MinimapGround(picture, half, level.Origin, height);
    }

    private static int Colour(CollisionMap map, byte[] away, int x, int y, double fx, double fy)
    {
        var far = away[y * map.Width + x];
        if (far > 0)
            return far > Glow ? 0 : Color.FromArgb(70 - 12 * far, 200, 150, 70).ToArgb();
        const double edge = 0.34;
        if ((fx < edge && !map.IsWalkable(x - 1, y)) || (fx > 1 - edge && !map.IsWalkable(x + 1, y))
            || (fy < edge && !map.IsWalkable(x, y - 1)) || (fy > 1 - edge && !map.IsWalkable(x, y + 1)))
        {
            return Color.FromArgb(214, 168, 84).ToArgb();
        }

        // (A faint grain, so a wide floor is not one flat patch.)
        var grain = (int)((uint)(x * 73856093 ^ y * 19349663) % 7);
        return Color.FromArgb(200, 58 + grain, 44 + grain, 32 + grain).ToArgb();
    }

    // How many subtiles each one is from the nearest that can be walked on: 0 on it, Glow + 1 for all farther off.
    private static byte[] Away(CollisionMap map)
    {
        var away = new byte[map.Width * map.Height];
        Array.Fill(away, (byte)(Glow + 1));
        var next = new Queue<(int X, int Y)>();
        for (var y = 0; y < map.Height; y++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                if (!map.IsWalkable(x, y))
                    continue;
                away[y * map.Width + x] = 0;
                next.Enqueue((x, y));
            }
        }

        while (next.TryDequeue(out var at))
        {
            var farther = (byte)(away[at.Y * map.Width + at.X] + 1);
            if (farther > Glow)
                continue;
            foreach (var (x, y) in ((int, int)[])[(at.X - 1, at.Y), (at.X + 1, at.Y), (at.X, at.Y - 1), (at.X, at.Y + 1)])
            {
                if (!map.Contains(x, y) || away[y * map.Width + x] <= farther)
                    continue;
                away[y * map.Width + x] = farther;
                next.Enqueue((x, y));
            }
        }

        return away;
    }

    /// <summary>Lets the pictures go.</summary>
    public void Dispose()
    {
        Picture.Dispose();
        Half.Dispose();
    }
}
