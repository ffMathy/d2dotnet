using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using D2Dotnet.Files;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>An item's picture: its pixels row by row from the top left, four bytes each (red, green, blue, opacity).</summary>
public sealed class ItemPicture
{
    internal ItemPicture(int width, int height, byte[] pixels) => (Width, Height, Pixels) = (width, height, pixels);

    /// <summary>Its width in pixels.</summary>
    public int Width { get; }

    /// <summary>Its height in pixels.</summary>
    public int Height { get; }

    /// <summary>The pixels: <see cref="Width"/> times <see cref="Height"/> times 4 bytes.</summary>
    public ReadOnlyMemory<byte> Pixels { get; }
}

/// <summary>
/// The pictures of items as the game's inventory shows them, from its files (<c>data/hd/global/ui/items</c>, the small
/// ones): a unique's or set piece's own where it has one, else its base's. Each is read once.
/// </summary>
public sealed class ItemArt
{
    private const string Lists = "data/hd/items/", Sprites = "data/hd/global/ui/items/";
    private const int HeaderSize = 0x28;

    private readonly GameDatabase _data;
    private readonly IGameFileProvider _files;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _bases, _uniques, _sets;
    private readonly ConcurrentDictionary<string, ItemPicture?> _pictures = new(StringComparer.Ordinal);

    /// <summary>The pictures in <paramref name="files"/> for <paramref name="data"/>'s items.</summary>
    public ItemArt(GameDatabase data, IGameFileProvider files)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(files);
        (_data, _files) = (data, files);
        _bases = new(() => Load("items.json", "asset"));
        _uniques = new(() => Load("uniques.json", "normal"));
        _sets = new(() => Load("sets.json", "normal"));
    }

    /// <summary>The item's picture, or null when the game's files have none.</summary>
    public ItemPicture? Of(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var own = !item.IsIdentified ? null : item.Quality switch
        {
            ItemQuality.Unique when !item.IsRuneword && _data.UniqueItems.Find(item.FileIndex) is { } unique => _uniques.Value.GetValueOrDefault(Key(unique.Name)),
            ItemQuality.Set when _data.SetItems.Find(item.FileIndex) is { } piece => _sets.Value.GetValueOrDefault(Key(piece.Name)),
            _ => null,
        };
        return (own is null ? null : Picture(item.Class, own)) ?? Of(item.Class);
    }

    /// <summary>A base item's, gem's or rune's picture, or null when the game's files have none.</summary>
    public ItemPicture? Of(ItemId item) =>
        _data.Items.Find(item) is { } info && _bases.Value.TryGetValue(info.Code, out var asset) ? Picture(item, asset) : null;

    private ItemPicture? Picture(ItemId item, string asset)
    {
        var folder = _data.Items.Find(item)?.Kind switch { ItemKind.Weapon => "weapon/", ItemKind.Armor => "armor/", _ => "misc/" };
        var path = asset.StartsWith("../", StringComparison.Ordinal) ? asset[3..] : folder + asset;
        return _pictures.GetOrAdd(path, p => Read(_files.ReadFile($"{Sprites}{p}.lowend.sprite")));
    }

    // "SpA1", a version, the first frame's width at 6, the sheet's width and height at 8 and 12, the pixels from 0x28.
    internal static ItemPicture? Read(byte[]? file)
    {
        if (file is not { Length: > HeaderSize } || !file.AsSpan(0, 4).SequenceEqual("SpA1"u8))
            return null;
        var bytes = file.AsSpan();
        int frame = BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), width = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]), height = BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
        if (frame <= 0 || width < frame || height is <= 0 or > 4096 || width > 4096 || file.Length < HeaderSize + width * height * 4)
            return null;
        var pixels = new byte[frame * height * 4];
        for (var y = 0; y < height; y++)
            bytes.Slice(HeaderSize + y * width * 4, frame * 4).CopyTo(pixels.AsSpan(y * frame * 4));
        return new ItemPicture(frame, height, pixels);
    }

    // [{"hax": {"asset": "axe/hand_axe"}}, ...]
    private IReadOnlyDictionary<string, string> Load(string list, string property)
    {
        var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_files.ReadFile(Lists + list) is not { } file)
            return assets;
        using var json = JsonDocument.Parse(file.AsMemory(file is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0));
        foreach (var entry in json.RootElement.EnumerateArray().SelectMany(e => e.EnumerateObject()))
        {
            if (entry.Value.ValueKind == JsonValueKind.Object && entry.Value.TryGetProperty(property, out var asset) && asset.GetString() is { Length: > 0 } name)
                assets.TryAdd(entry.Name, name);
        }

        return assets;
    }

    // "Mara's Kaleidoscope" is listed as "maras_kaleidoscope".
    private static string Key(string name) =>
        string.Concat(name.ToLowerInvariant().Select(c => c is ' ' or '-' ? "_" : char.IsLetterOrDigit(c) ? c.ToString() : ""));
}
