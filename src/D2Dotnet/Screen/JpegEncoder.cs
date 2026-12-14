using System.Collections.Immutable;
using System.Runtime.Intrinsics;

namespace D2Dotnet.Screen;

/// <summary>
/// A baseline JPEG encoder (ITU T.81): YCbCr without subsampling, the standard quantization tables of Annex K scaled
/// by quality as libjpeg does, and the standard Huffman tables of Annex K.3. Small and dependency-free: a game
/// screenshot comes out about fifteen times smaller than as PNG.
/// </summary>
internal static class JpegEncoder
{
    // The natural (row-major) index of each coefficient in zigzag order.
    private static readonly ImmutableArray<byte> ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private static readonly ImmutableArray<byte> LuminanceQuantization =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];

    private static readonly ImmutableArray<byte> ChrominanceQuantization =
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    ];

    private static readonly ImmutableArray<byte> DcLuminanceBits = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly ImmutableArray<byte> DcChrominanceBits = [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static readonly ImmutableArray<byte> DcValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static readonly ImmutableArray<byte> AcLuminanceBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d];
    private static readonly ImmutableArray<byte> AcChrominanceBits = [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];

    private static readonly ImmutableArray<byte> AcLuminanceValues =
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08,
        0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59,
        0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6,
        0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
        0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8, 0xf9, 0xfa,
    ];

    private static readonly ImmutableArray<byte> AcChrominanceValues =
    [
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71, 0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91,
        0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0, 0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
        0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58,
        0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4,
        0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
        0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8, 0xf9, 0xfa,
    ];

    // cos((2x + 1) u pi / 16) scaled by C(u) / 2: the forward DCT's basis, [u * 8 + x].
    private static readonly ImmutableArray<float> Basis = [.. BuildBasis()];

    private static float[] BuildBasis()
    {
        var basis = new float[64];
        for (var u = 0; u < 8; u++)
        {
            var c = u == 0 ? 1 / MathF.Sqrt(2) : 1f;
            for (var x = 0; x < 8; x++)
                basis[u * 8 + x] = c / 2 * MathF.Cos((2 * x + 1) * u * MathF.PI / 16);
        }

        return basis;
    }

    /// <summary>Writes BGRA pixels (row by row from the top) as a baseline JPEG of the quality (1 to 100).</summary>
    public static void Write(Stream output, int width, int height, byte[] bgra, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        var scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var luminance = Scaled(LuminanceQuantization.AsSpan(), scale);
        var chrominance = Scaled(ChrominanceQuantization.AsSpan(), scale);

        // Header: SOI, JFIF, the two quantization tables (in zigzag order), the frame, the four Huffman tables, the scan.
        output.Write([0xFF, 0xD8]);
        output.Write([0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        WriteQuantization(output, 0, luminance);
        WriteQuantization(output, 1, chrominance);
        output.Write([0xFF, 0xC0, 0, 17, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x11, 0, 2, 0x11, 1, 3, 0x11, 1]);
        WriteHuffman(output, 0x00, DcLuminanceBits.AsSpan(), DcValues.AsSpan());
        WriteHuffman(output, 0x10, AcLuminanceBits.AsSpan(), AcLuminanceValues.AsSpan());
        WriteHuffman(output, 0x01, DcChrominanceBits.AsSpan(), DcValues.AsSpan());
        WriteHuffman(output, 0x11, AcChrominanceBits.AsSpan(), AcChrominanceValues.AsSpan());
        output.Write([0xFF, 0xDA, 0, 12, 3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0]);

        var dcLuminance = Codes(DcLuminanceBits.AsSpan(), DcValues.AsSpan());
        var acLuminance = Codes(AcLuminanceBits.AsSpan(), AcLuminanceValues.AsSpan());
        var dcChrominance = Codes(DcChrominanceBits.AsSpan(), DcValues.AsSpan());
        var acChrominance = Codes(AcChrominanceBits.AsSpan(), AcChrominanceValues.AsSpan());

        var bits = new BitWriter(output);
        var (y, cb, cr) = (new float[64], new float[64], new float[64]);
        var coefficients = new int[64];
        int lastY = 0, lastCb = 0, lastCr = 0;
        for (var top = 0; top < height; top += 8)
        {
            for (var left = 0; left < width; left += 8)
            {
                // The block's pixels in YCbCr, centred on 0; past the edge, the edge pixel again.
                for (var row = 0; row < 8; row++)
                {
                    var py = Math.Min(top + row, height - 1);
                    for (var column = 0; column < 8; column++)
                    {
                        var px = Math.Min(left + column, width - 1);
                        var i = (py * width + px) * 4;
                        float b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                        var k = row * 8 + column;
                        y[k] = 0.299f * r + 0.587f * g + 0.114f * b - 128;
                        cb[k] = -0.168736f * r - 0.331264f * g + 0.5f * b;
                        cr[k] = 0.5f * r - 0.418688f * g - 0.081312f * b;
                    }
                }

                lastY = EncodeBlock(bits, y, luminance, lastY, dcLuminance, acLuminance, coefficients);
                lastCb = EncodeBlock(bits, cb, chrominance, lastCb, dcChrominance, acChrominance, coefficients);
                lastCr = EncodeBlock(bits, cr, chrominance, lastCr, dcChrominance, acChrominance, coefficients);
            }
        }

        bits.Flush();
        output.Write([0xFF, 0xD9]);
    }

    private static byte[] Scaled(ReadOnlySpan<byte> table, int scale)
    {
        var scaled = new byte[64];
        for (var i = 0; i < 64; i++)
            scaled[i] = (byte)Math.Clamp((table[i] * scale + 50) / 100, 1, 255);
        return scaled;
    }

    private static void WriteQuantization(Stream output, byte id, ReadOnlySpan<byte> table)
    {
        output.Write([0xFF, 0xDB, 0, 67, id]);
        for (var k = 0; k < 64; k++)
            output.WriteByte(table[ZigZag[k]]);
    }

    private static void WriteHuffman(Stream output, byte classAndId, ReadOnlySpan<byte> bits, ReadOnlySpan<byte> values)
    {
        var length = 2 + 1 + 16 + values.Length;
        output.Write([0xFF, 0xC4, (byte)(length >> 8), (byte)length, classAndId]);
        output.Write(bits);
        output.Write(values);
    }

    // The canonical Huffman code (code, length) of each symbol (T.81 Annex C).
    private static (ushort Code, byte Length)[] Codes(ReadOnlySpan<byte> bits, ReadOnlySpan<byte> values)
    {
        var codes = new (ushort, byte)[256];
        var code = 0;
        var k = 0;
        for (var length = 1; length <= 16; length++)
        {
            for (var n = 0; n < bits[length - 1]; n++)
                codes[values[k++]] = ((ushort)code++, (byte)length);
            code <<= 1;
        }

        return codes;
    }

    // One 8 by 8 block: the forward DCT, quantized in zigzag order, the DC as the difference from the last block's, the
    // ACs as runs of zeros; the new DC is returned.
    private static int EncodeBlock(BitWriter bits, float[] block, byte[] quantization, int lastDc,
        (ushort Code, byte Length)[] dc, (ushort Code, byte Length)[] ac, int[] coefficients)
    {
        // The transform in eight lanes at a time, once down the columns and once along the rows (transposed between).
        Span<float> half = stackalloc float[64];
        Span<float> whole = stackalloc float[64];
        Transform(block, half);
        Transform(half, whole);
        for (var natural = 0; natural < 64; natural++)
            coefficients[natural] = (int)MathF.Round(whole[natural] / quantization[natural]);

        var dcValue = coefficients[0];
        var diff = dcValue - lastDc;
        var category = Category(diff);
        bits.Write(dc[category].Code, dc[category].Length);
        bits.Write(Magnitude(diff, category), category);

        var zeros = 0;
        for (var k = 1; k < 64; k++)
        {
            var value = coefficients[ZigZag[k]];
            if (value == 0)
            {
                zeros++;
                continue;
            }

            while (zeros >= 16)
            {
                bits.Write(ac[0xF0].Code, ac[0xF0].Length); // sixteen zeros
                zeros -= 16;
            }

            var size = Category(value);
            var symbol = (zeros << 4) | size;
            bits.Write(ac[symbol].Code, ac[symbol].Length);
            bits.Write(Magnitude(value, size), size);
            zeros = 0;
        }

        if (zeros > 0)
            bits.Write(ac[0x00].Code, ac[0x00].Length); // the end of the block

        return dcValue;
    }

    // The one-dimensional DCT of each of the block's columns, written transposed.
    private static void Transform(ReadOnlySpan<float> block, Span<float> transposed)
    {
        var basis = Basis.AsSpan();
        Span<float> lane = stackalloc float[8];
        for (var v = 0; v < 8; v++)
        {
            var sum = Vector256<float>.Zero;
            for (var y = 0; y < 8; y++)
                sum += Vector256.Create(block.Slice(y * 8, 8)) * basis[v * 8 + y];
            sum.CopyTo(lane);
            for (var x = 0; x < 8; x++)
                transposed[x * 8 + v] = lane[x];
        }
    }

    private static int Category(int value) => 32 - int.LeadingZeroCount(Math.Abs(value));

    // The value's low bits as T.81 writes them: negative values one less (so their leading bit is 0).
    private static int Magnitude(int value, int category) => (value < 0 ? value - 1 : value) & ((1 << category) - 1);

    private sealed class BitWriter(Stream output)
    {
        private uint _buffer;
        private int _count;

        public void Write(int value, int length)
        {
            // (At most 7 bits left over and 16 new ones.)
            _buffer = (_buffer << length) | ((uint)value & ((1u << length) - 1));
            _count += length;
            while (_count >= 8)
                Emit();
        }

        // The last byte padded with ones.
        public void Flush()
        {
            while (_count != 0)
                Write(1, 1);
        }

        private void Emit()
        {
            _count -= 8;
            var b = (byte)(_buffer >> _count);
            output.WriteByte(b);
            if (b == 0xFF)
                output.WriteByte(0); // stuffed
        }
    }
}
