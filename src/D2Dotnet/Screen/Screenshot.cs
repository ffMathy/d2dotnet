using System.Collections.Immutable;
using System.Buffers.Binary;
using System.IO.Compression;

namespace D2Dotnet.Screen;

/// <summary>A picture of the game window: <see cref="Width"/> by <see cref="Height"/> pixels, 4 bytes each (blue, green, red, unused), row by row from the top.</summary>
public sealed class Screenshot
{
    private readonly byte[] _pixels;

    /// <summary>A picture over BGRA pixels, row by row from the top.</summary>
    /// <exception cref="ArgumentException"><paramref name="pixels"/> does not hold width × height × 4 bytes.</exception>
    public Screenshot(int width, int height, byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length != width * height * 4)
            throw new ArgumentException($"A {width}x{height} picture needs {width * height * 4} bytes, not {pixels.Length}.", nameof(pixels));
        (Width, Height, _pixels) = (width, height, pixels);
    }

    /// <summary>The width, in pixels.</summary>
    public int Width { get; }

    /// <summary>The height, in pixels.</summary>
    public int Height { get; }

    /// <summary>The colour of a pixel, (0, 0) being the top-left corner.</summary>
    public (byte Red, byte Green, byte Blue) this[int x, int y]
    {
        get
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
                throw new ArgumentOutOfRangeException(x < 0 || x >= Width ? nameof(x) : nameof(y));
            var i = (y * Width + x) * 4;
            return (_pixels[i + 2], _pixels[i + 1], _pixels[i]);
        }
    }

    /// <summary>True when every pixel is black: what a capture of a minimized or unrendered window gives.</summary>
    public bool IsBlank
    {
        get
        {
            for (var i = 0; i < _pixels.Length; i += 4)
            {
                if (_pixels[i] != 0 || _pixels[i + 1] != 0 || _pixels[i + 2] != 0)
                    return false;
            }

            return true;
        }
    }

    /// <summary>The picture at half its width and height, each pixel the mean of the four it stands for (a quarter of the bytes).</summary>
    public Screenshot Half()
    {
        int width = Math.Max(1, Width / 2), height = Math.Max(1, Height / 2);
        var half = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            int top = Math.Min(2 * y, Height - 1) * Width * 4, below = Math.Min(2 * y + 1, Height - 1) * Width * 4;
            for (var x = 0; x < width; x++)
            {
                int left = Math.Min(2 * x, Width - 1) * 4, right = Math.Min(2 * x + 1, Width - 1) * 4, to = (y * width + x) * 4;
                for (var c = 0; c < 4; c++)
                    half[to + c] = (byte)((_pixels[top + left + c] + _pixels[top + right + c] + _pixels[below + left + c] + _pixels[below + right + c] + 2) / 4);
            }
        }

        return new Screenshot(width, height, half);
    }

    /// <summary>A part of the picture.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The part is not inside the picture.</exception>
    public Screenshot Crop(Rect area)
    {
        if (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 || area.X + area.Width > Width || area.Y + area.Height > Height)
            throw new ArgumentOutOfRangeException(nameof(area), $"{area} is not inside the {Width}x{Height} picture.");
        var pixels = new byte[area.Width * area.Height * 4];
        for (var row = 0; row < area.Height; row++)
            Array.Copy(_pixels, ((area.Y + row) * Width + area.X) * 4, pixels, row * area.Width * 4, area.Width * 4);
        return new Screenshot(area.Width, area.Height, pixels);
    }

    /// <summary>
    /// The picture with a layer drawn over it: <paramref name="layer"/> holds <paramref name="width"/> by
    /// <paramref name="height"/> premultiplied BGRA pixels, row by row from the top, stretched over the whole picture
    /// (an overlay drawn at another scale than the capture's).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="layer"/> does not hold width × height × 4 bytes.</exception>
    public Screenshot WithLayer(int width, int height, byte[] layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (width <= 0 || height <= 0 || layer.Length != width * height * 4)
            throw new ArgumentException($"A {width}x{height} layer needs {width * height * 4} bytes.", nameof(layer));
        var pixels = (byte[])_pixels.Clone();
        for (var y = 0; y < Height; y++)
        {
            var ly = y * height / Height;
            for (var x = 0; x < Width; x++)
            {
                var l = (ly * width + x * width / Width) * 4;
                var alpha = layer[l + 3];
                if (alpha == 0)
                    continue;
                var p = (y * Width + x) * 4;
                for (var c = 0; c < 3; c++)
                    pixels[p + c] = (byte)Math.Min(255, layer[l + c] + pixels[p + c] * (255 - alpha) / 255);
            }
        }

        return new Screenshot(Width, Height, pixels);
    }

    /// <summary>Writes the picture as a PNG file (8-bit RGB).</summary>
    public void SavePng(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var file = File.Create(path);
        WritePng(file);
    }

    /// <summary>
    /// Writes the picture as a baseline JPEG file of the <paramref name="quality"/> (1 to 100): a game screenshot about
    /// fifteen times smaller than as PNG, for keeping many of them.
    /// </summary>
    public void SaveJpeg(string path, int quality = 75)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var file = new BufferedStream(File.Create(path), 1 << 16);
        WriteJpeg(file, quality);
    }

    /// <summary>Writes the picture as a baseline JPEG of the <paramref name="quality"/> (1 to 100) to <paramref name="output"/>.</summary>
    public void WriteJpeg(Stream output, int quality = 75)
    {
        ArgumentNullException.ThrowIfNull(output);
        JpegEncoder.Write(output, Width, Height, _pixels, quality);
    }

    /// <summary>Writes the picture as PNG (8-bit RGB) to <paramref name="output"/>.</summary>
    public void WritePng(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 8;  // bits per channel
        header[9] = 2;  // RGB
        WriteChunk(output, "IHDR", header);

        // Each row: filter type 0 (none), then RGB.
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + Width * 3];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var i = (y * Width + x) * 4;
                    row[1 + x * 3] = _pixels[i + 2];
                    row[2 + x * 3] = _pixels[i + 1];
                    row[3 + x * 3] = _pixels[i];
                }

                zlib.Write(row);
            }
        }

        WriteChunk(output, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND", []);
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        Span<byte> name = [(byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]];
        output.Write(name);
        output.Write(data);
        var crc = Crc32.Update(Crc32.Update(0xFFFF_FFFF, name), data) ^ 0xFFFF_FFFF;
        Span<byte> check = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(check, crc);
        output.Write(check);
    }

    // The CRC-32 PNG chunks end with (polynomial 0xEDB88320, the zlib one).
    private static class Crc32
    {
        private static readonly ImmutableArray<uint> Table = [.. Build()];

        private static uint[] Build()
        {
            var table = new uint[256];
            for (var n = 0u; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB8_8320 ^ (c >> 1) : c >> 1;
                table[n] = c;
            }

            return table;
        }

        public static uint Update(uint crc, ReadOnlySpan<byte> data)
        {
            foreach (var b in data)
                crc = Table[(int)((crc ^ b) & 0xFF)] ^ (crc >> 8);
            return crc;
        }
    }
}
