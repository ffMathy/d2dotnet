using System.Collections.Concurrent;
using D2Dotnet.Files;

namespace D2Dotnet.Data;

/// <summary>
/// The pictures of the game's own interface (the inventory's frame, the silhouettes in its empty slots, a socket), from its
/// files (<c>data/hd/global/ui</c>, the small ones). Each is read once.
/// </summary>
public sealed class InterfaceArt
{
    private readonly IGameFileProvider _files;
    private readonly ConcurrentDictionary<string, ItemPicture?> _pictures = new(StringComparer.Ordinal);

    /// <summary>The pictures in <paramref name="files"/>.</summary>
    public InterfaceArt(IGameFileProvider files)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
    }

    /// <summary>The first picture of <paramref name="name"/> ("panel/inventory/background"), or null when the game's files have none.</summary>
    public ItemPicture? Of(string name) => _pictures.GetOrAdd(name, n => ItemArt.Read(_files.ReadFile($"data/hd/global/ui/{n}.lowend.sprite")));
}
