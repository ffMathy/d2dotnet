using System.Buffers.Binary;
using System.IO.Compression;
using D2Dotnet.Screen;

namespace D2Dotnet.Tests.Screen;

/// <summary>Screenshots as pixels and as PNG, on hand-made pictures.</summary>
public sealed class ScreenshotTests
{
    // A 3x2 picture: red, green, blue on top; white, black, grey below (BGRA).
    private static Screenshot Picture() => new(3, 2,
    [
        0, 0, 255, 0, /**/ 0, 255, 0, 0, /**/ 255, 0, 0, 0,
        255, 255, 255, 0, /**/ 0, 0, 0, 0, /**/ 128, 128, 128, 0,
    ]);

    [Fact]
    public void Pixels_AreRedGreenBlue_FromTheTopLeft()
    {
        var picture = Picture();
        Assert.Equal((255, 0, 0), picture[0, 0]);
        Assert.Equal((0, 0, 255), picture[2, 0]);
        Assert.Equal((128, 128, 128), picture[2, 1]);
        Assert.False(picture.IsBlank);
        Assert.True(new Screenshot(2, 2, new byte[16]).IsBlank);
        Assert.Throws<ArgumentOutOfRangeException>(() => picture[3, 0]);
        Assert.Throws<ArgumentException>(() => new Screenshot(3, 2, new byte[5]));
    }

    [Fact]
    public void Crop_KeepsThePart()
    {
        var part = Picture().Crop(new Rect(1, 0, 2, 2));
        Assert.Equal((2, 2), (part.Width, part.Height));
        Assert.Equal((0, 255, 0), part[0, 0]);
        Assert.Equal((128, 128, 128), part[1, 1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Picture().Crop(new Rect(2, 0, 2, 1)));
    }

    [Fact]
    public void WritePng_IsAValidPngOfThePixels()
    {
        using var png = new MemoryStream();
        Picture().WritePng(png);
        var bytes = png.ToArray();

        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], bytes[..8]);
        var chunks = Chunks(bytes);
        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks.Select(c => c.Type));

        var header = chunks[0].Data;
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(header));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)));
        Assert.Equal((8, 2), (header[8], header[9]));

        using var zlib = new ZLibStream(new MemoryStream(chunks[1].Data), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        Assert.Equal(new byte[]
        {
            0, 255, 0, 0, 0, 255, 0, 0, 0, 255,
            0, 255, 255, 255, 0, 0, 0, 128, 128, 128,
        }, raw.ToArray());
    }

    // The chunks of a PNG, each with its CRC checked.
    private static List<(string Type, byte[] Data)> Chunks(byte[] png)
    {
        var chunks = new List<(string, byte[])>();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, length).ToArray();
            var crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length));
            Assert.Equal(Crc(png.AsSpan(at + 4, 4 + length)), crc);
            chunks.Add((type, data));
            at += 12 + length;
        }

        return chunks;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFF_FFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB8_8320 ^ (crc >> 1) : crc >> 1;
        }

        return crc ^ 0xFFFF_FFFF;
    }
    [Fact]
    public void Jpeg_IsABaselineFile_WithTheSizeInItsFrame()
    {
        // A 20x13 gradient: not a multiple of the 8x8 blocks either way.
        var pixels = new byte[20 * 13 * 4];
        for (var i = 0; i < 20 * 13; i++)
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]) = ((byte)(i * 3), (byte)(i * 7), (byte)(255 - i));
        using var output = new MemoryStream();
        new Screenshot(20, 13, pixels).WriteJpeg(output, quality: 80);
        var jpeg = output.ToArray();

        Assert.Equal([0xFF, 0xD8], jpeg[..2]);
        Assert.Equal([0xFF, 0xD9], jpeg[^2..]);
        int Marker(byte code, int from) => Enumerable.Range(from, jpeg.Length - from - 1).First(i => jpeg[i] == 0xFF && jpeg[i + 1] == code) + 1;
        var frame = Marker(0xC0, 2);
        Assert.Equal(13, BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(frame + 4)));
        Assert.Equal(20, BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(frame + 6)));
        // In the entropy-coded data every 0xFF is stuffed with a 0 (no marker until the end).
        var scan = Marker(0xDA, frame) + 13;
        for (var i = scan; i < jpeg.Length - 2; i++)
        {
            if (jpeg[i] == 0xFF)
                Assert.Equal(0, jpeg[++i]);
        }
    }

    [Fact]
    public void Jpeg_OfAFlatPicture_IsSmall()
    {
        var pixels = new byte[640 * 480 * 4];
        Array.Fill(pixels, (byte)90);
        using var jpeg = new MemoryStream();
        new Screenshot(640, 480, pixels).WriteJpeg(jpeg);
        Assert.InRange(jpeg.Length, 600, 20_000);
    }

    [Fact]
    public void WithLayer_BlendsAStretchedPremultipliedLayerOver()
    {
        // A 2x2 grey picture; a 1x1 layer of half-transparent red (premultiplied: 128 red at alpha 128) covers it all.
        var pixels = Enumerable.Repeat((byte)100, 2 * 2 * 4).ToArray();
        var blended = new Screenshot(2, 2, pixels).WithLayer(1, 1, [0, 0, 128, 128]);
        Assert.Equal((Red: (byte)177, Green: (byte)49, Blue: (byte)49), blended[1, 1]);
        // A clear layer leaves it as it was.
        Assert.Equal((Red: (byte)100, Green: (byte)100, Blue: (byte)100), new Screenshot(2, 2, pixels).WithLayer(1, 1, [0, 0, 0, 0])[0, 0]);
    }
}
