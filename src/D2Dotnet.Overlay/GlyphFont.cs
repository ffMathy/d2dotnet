using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;

namespace D2Dotnet.Overlay;

/// <summary>
/// The game's title font (Exocet, an OpenType font with PostScript outlines) as outlines to fill at any size: GDI+ does not
/// load such a font, GDI does. A letter it lacks is the other font's; without the game's files every letter is.
/// </summary>
internal sealed class GlyphFont : IDisposable
{
    // (The size the outlines are taken at: they are scaled down from there.)
    private const int Size = 1024;

    private readonly Dictionary<char, (GraphicsPath Outline, float Advance)> _glyphs = [];
    private readonly FontFamily _other;
    private nint _bytes, _resource, _dc, _font, _before;

    /// <summary>The font in <paramref name="file"/> (null: none), with <paramref name="other"/> for what it lacks.</summary>
    public GlyphFont(byte[]? file, FontFamily other)
    {
        _other = other;
        if (file is null || FamilyOf(file) is not { } family)
            return;
        _bytes = Marshal.AllocCoTaskMem(file.Length);
        Marshal.Copy(file, 0, _bytes, file.Length);
        _resource = AddFontMemResourceEx(_bytes, (uint)file.Length, 0, out _);
        if (_resource == 0)
            return;
        _dc = CreateCompatibleDC(0);
        _font = CreateFontW(-Size, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 4, 0, family);
        _before = SelectObject(_dc, _font);
        var chosen = new StringBuilder(64);
        _ = GetTextFaceW(_dc, chosen.Capacity, chosen);
        IsTheGames = chosen.ToString() == family;
        _ = SetTextAlign(_dc, 24); // TA_BASELINE
        _ = SetBkMode(_dc, 1); // TRANSPARENT
    }

    /// <summary>True when the game's font is there.</summary>
    public bool IsTheGames { get; }

    /// <summary>How wide a text is at a size of 1.</summary>
    public float Width(string text) => text.Sum(c => Glyph(c).Advance);

    /// <summary>Writes a text with the top of its line at <paramref name="y"/>.</summary>
    public void Draw(Graphics g, string text, Brush ink, float x, float y, float em)
    {
        // (The foot of the letters, as the game sets them in a line.)
        var foot = y + 0.83f * em;
        using var line = new GraphicsPath(FillMode.Winding);
        foreach (var c in text)
        {
            var (outline, advance) = Glyph(c);
            if (outline.PointCount > 0)
            {
                using var at = new Matrix(em, 0, 0, em, x, foot);
                using var letter = (GraphicsPath)outline.Clone();
                letter.Transform(at);
                line.AddPath(letter, connect: false);
            }

            x += advance * em;
        }

        g.FillPath(ink, line);
    }

    private (GraphicsPath Outline, float Advance) Glyph(char c)
    {
        if (!_glyphs.TryGetValue(c, out var glyph))
            _glyphs[c] = glyph = (IsTheGames ? Outline(c) : null) ?? Other(c);
        return glyph;
    }

    private (GraphicsPath, float)? Outline(char c)
    {
        var index = new ushort[1];
        if (GetGlyphIndicesW(_dc, c.ToString(), 1, index, 1) == uint.MaxValue || index[0] == 0xFFFF)
            return null;
        _ = GetTextExtentPoint32W(_dc, c.ToString(), 1, out var extent);
        _ = BeginPath(_dc);
        _ = TextOutW(_dc, 0, 0, c.ToString(), 1);
        _ = EndPath(_dc);
        var path = new GraphicsPath(FillMode.Winding);
        var count = GetPath(_dc, null, null, 0);
        if (count <= 0)
            return (path, extent.X / (float)Size);
        var (points, kinds) = (new PointI[count], new byte[count]);
        _ = GetPath(_dc, points, kinds, count);
        PointF At(int i) => new(points[i].X / (float)Size, points[i].Y / (float)Size);
        for (var i = 0; i < count; i++)
        {
            switch (kinds[i] & ~1)
            {
                case 6: // PT_MOVETO
                    path.StartFigure();
                    break;
                case 2: // PT_LINETO
                    path.AddLine(At(i - 1), At(i));
                    break;
                case 4: // PT_BEZIERTO, three points
                    path.AddBezier(At(i - 1), At(i), At(i + 1), At(i + 2));
                    i += 2;
                    break;
            }

            if ((kinds[i] & 1) != 0) // PT_CLOSEFIGURE
                path.CloseFigure();
        }

        return (path, extent.X / (float)Size);
    }

    private (GraphicsPath, float) Other(char c)
    {
        var style = _other.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        using var font = new Font(_other, 100, style, GraphicsUnit.Pixel);
        using var ruler = new Bitmap(1, 1);
        using var g = Graphics.FromImage(ruler);
        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        var path = new GraphicsPath(FillMode.Winding);
        // (From the top of the line; its foot is the font's ascent under that.)
        path.AddString(c.ToString(), _other, (int)style, 1, new PointF(0, -_other.GetCellAscent(style) / (float)_other.GetEmHeight(style)), format);
        return (path, g.MeasureString(c.ToString(), font, PointF.Empty, format).Width / 100);
    }

    // The family's name in the font's "name" table: the one for Windows, which differs from the one for others.
    private static string? FamilyOf(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12)
            return null;
        int tables = BinaryPrimitives.ReadUInt16BigEndian(file[4..]);
        for (var i = 0; i < tables && 12 + (i + 1) * 16 <= file.Length; i++)
        {
            var entry = file[(12 + i * 16)..];
            if (!entry[..4].SequenceEqual("name"u8))
                continue;
            var table = file[(int)BinaryPrimitives.ReadUInt32BigEndian(entry[8..])..];
            int names = BinaryPrimitives.ReadUInt16BigEndian(table[2..]), texts = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
            for (var n = 0; n < names; n++)
            {
                var name = table[(6 + n * 12)..];
                int platform = BinaryPrimitives.ReadUInt16BigEndian(name), id = BinaryPrimitives.ReadUInt16BigEndian(name[6..]),
                    length = BinaryPrimitives.ReadUInt16BigEndian(name[8..]), offset = BinaryPrimitives.ReadUInt16BigEndian(name[10..]);
                if (platform == 3 && id == 1)
                    return Encoding.BigEndianUnicode.GetString(table.Slice(texts + offset, length));
            }
        }

        return null;
    }

    /// <summary>Lets the font and its outlines go.</summary>
    public void Dispose()
    {
        foreach (var (outline, _) in _glyphs.Values)
            outline.Dispose();
        _glyphs.Clear();
        if (_dc != 0)
        {
            _ = SelectObject(_dc, _before);
            _ = DeleteObject(_font);
            _ = DeleteDC(_dc);
        }

        if (_resource != 0)
            _ = RemoveFontMemResourceEx(_resource);
        if (_bytes != 0)
            Marshal.FreeCoTaskMem(_bytes);
        (_dc, _resource, _bytes) = (0, 0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointI
    {
        public int X, Y;
    }

    [DllImport("gdi32.dll")]
    private static extern nint AddFontMemResourceEx(nint file, uint size, nint reserved, out uint fonts);

    [DllImport("gdi32.dll")]
    private static extern bool RemoveFontMemResourceEx(nint resource);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint pitch, string family);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetTextFaceW(nint dc, int size, StringBuilder name);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextAlign(nint dc, uint align);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(nint dc, int mode);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetGlyphIndicesW(nint dc, string text, int count, [Out] ushort[] indices, uint flags);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetTextExtentPoint32W(nint dc, string text, int count, out PointI size);

    [DllImport("gdi32.dll")]
    private static extern bool BeginPath(nint dc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TextOutW(nint dc, int x, int y, string text, int count);

    [DllImport("gdi32.dll")]
    private static extern bool EndPath(nint dc);

    [DllImport("gdi32.dll")]
    private static extern int GetPath(nint dc, [Out] PointI[]? points, [Out] byte[]? kinds, int size);
}
