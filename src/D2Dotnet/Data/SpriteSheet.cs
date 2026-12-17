using System.Buffers.Binary;

namespace D2Dotnet.Data;

/// <summary>
/// A picture of one of the game's HD sprite sheets (<c>.lowend.sprite</c>): the skills' icons (several a sheet) and the
/// items' pictures (one, or the first of a few) are read through it alike.
/// </summary>
internal static class SpriteSheet
{
    private const int HeaderSize = 0x28;

    /// <summary>
    /// The <paramref name="cel"/>th picture of a sheet: "SpA1", the sheet's width and height at 8 and 12, the number of
    /// pictures at 0x14, the pixels from 0x28, the pictures side by side, each the sheet's width over their number.
    /// </summary>
    /// <remarks>
    /// (The 16-bit number at 6 is not the pictures' width: it is 65 in the Sorceress's sheet, whose 60 pictures are 67 wide
    /// in 4020. Cut at 65, each icon slid 2 more a cel into the next: Frozen Orb, cel 56, showed half of another. The
    /// user, 17 December 2026: "misaligned and wrong and show the wrong icons".)
    /// </remarks>
    internal static ItemPicture? Frame(byte[]? file, int cel)
    {
        if (file is not { Length: > HeaderSize } || !file.AsSpan(0, 4).SequenceEqual("SpA1"u8) || cel < 0)
            return null;
        var bytes = file.AsSpan();
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]), height = BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]),
            count = BinaryPrimitives.ReadInt32LittleEndian(bytes[0x14..]);
        var frame = count > 0 && width % count == 0 ? width / count : BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]);
        if (frame <= 0 || width < frame || height is <= 0 or > 4096 || width > 1 << 16 || file.Length < HeaderSize + (long)width * height * 4 || (cel + 1) * frame > width)
            return null;
        var pixels = new byte[frame * height * 4];
        for (var y = 0; y < height; y++)
            bytes.Slice(HeaderSize + ((y * width) + (cel * frame)) * 4, frame * 4).CopyTo(pixels.AsSpan(y * frame * 4));
        return new ItemPicture(frame, height, pixels);
    }
}
