using System.Buffers.Binary;
using System.Collections.Concurrent;
using D2Dotnet.Files;


namespace D2Dotnet.Data;

/// <summary>
/// The icons of skills as the game's skill tree and skill menu show them, from its files: one sheet a class
/// (<c>data/hd/global/ui/spells/sorceress/soskillicon</c>, the small ones; the skills of no class in
/// <c>spells/submenu/skillicon</c>), the skill's picture the one skilldesc.txt's <c>IconCel</c> names. The class's folder
/// and the sheet's two letters are playerclass.txt's name and code of skills.txt's <c>charclass</c>. Each is read once.
/// </summary>
public sealed class SkillArt
{
    private const string Spells = "data/hd/global/ui/spells/";
    private const int HeaderSize = 0x28;

    private readonly IGameFileProvider _files;
    private readonly Lazy<IReadOnlyDictionary<SkillId, (string Sheet, int Cel)>> _cels;
    private readonly ConcurrentDictionary<string, byte[]?> _sheets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<SkillId, ItemPicture?> _pictures = new();

    /// <summary>The icons in <paramref name="files"/> of <paramref name="data"/>'s skills.</summary>
    public SkillArt(GameDatabase data, IGameFileProvider files)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        _cels = new(() => Cels(data));
    }

    /// <summary>The skill's icon, or null when the game's files have none.</summary>
    public ItemPicture? Of(SkillId skill) =>
        _pictures.GetOrAdd(skill, s => _cels.Value.TryGetValue(s, out var at) ? Frame(_sheets.GetOrAdd(at.Sheet, p => _files.ReadFile($"{Spells}{p}.lowend.sprite")), at.Cel) : null);

    // skills.txt's charclass and skilldesc, skilldesc.txt's IconCel, playerclass.txt's names of the codes.
    private static Dictionary<SkillId, (string Sheet, int Cel)> Cels(GameDatabase data)
    {
        var cels = new Dictionary<SkillId, (string, int)>();
        if (data.GetTable("skills") is not { } skills || data.GetTable("skilldesc") is not { } descs)
            return cels;
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (data.GetTable("playerclass") is { } classes && classes.GetColumnIndex("Player Class") is var name and >= 0 && classes.GetColumnIndex("Code") is var code and >= 0)
        {
            for (var row = 0; row < classes.RowCount; row++)
            {
                if (classes.GetString(row, code) is { Length: >= 2 } c)
                    folders.TryAdd(c, $"{classes.GetString(row, name).ToLowerInvariant()}/{c[..2].ToLowerInvariant()}skillicon");
            }
        }

        var (descName, iconCel) = (descs.GetColumnIndex("skilldesc"), descs.GetColumnIndex("IconCel"));
        var icons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; descName >= 0 && iconCel >= 0 && row < descs.RowCount; row++)
        {
            if (!descs.IsEmpty(row, descName) && !descs.IsEmpty(row, iconCel))
                icons.TryAdd(descs.GetString(row, descName), descs.GetInt32(row, iconCel));
        }

        var (id, charClass, desc) = (skills.FindColumn("*Id", "Id"), skills.GetColumnIndex("charclass"), skills.GetColumnIndex("skilldesc"));
        for (var row = 0; id >= 0 && desc >= 0 && row < skills.RowCount; row++)
        {
            if (!skills.TryGetInt64(row, id, out var value) || !icons.TryGetValue(skills.GetString(row, desc), out var cel))
                continue;
            var owner = charClass >= 0 ? skills.GetString(row, charClass) : "";
            var sheet = owner.Length == 0 ? "submenu/skillicon" : folders.GetValueOrDefault(owner);
            if (sheet is not null)
                cels.TryAdd((SkillId)value, (sheet, cel));
        }

        return cels;
    }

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
