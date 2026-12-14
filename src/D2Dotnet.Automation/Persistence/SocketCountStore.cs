namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// Socket counts read at purchase or on the ground (a carried item's socket count does not always read), by the item's
/// fingerprint (its unit id changes with every game), kept so a restart keeps its bases. Written through; thread-safe.
/// </summary>
/// <remarks>
/// Default <see cref="SocketCountFileStore"/>, a text file in the <see cref="DataFolder"/>. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="ISocketCountStore"/></example>
public interface ISocketCountStore
{
    /// <summary>The socket count kept for the item of <paramref name="fingerprint"/>.</summary>
    bool TryGet(string fingerprint, out int sockets);

    /// <summary>Keeps <paramref name="sockets"/> for <paramref name="fingerprint"/>, and writes the counts.</summary>
    void Set(string fingerprint, int sockets);
}

/// <summary>
/// <see cref="ISocketCountStore"/> in <c>known-sockets.txt</c>, <c>fingerprint=count</c> lines (split at the last
/// <c>=</c>, as a fingerprint holds some), as the SampleBot's Runewords kept it. Read on first use; an error reading
/// or writing is ignored.
/// </summary>
public sealed class SocketCountFileStore(DataFolder folder) : ISocketCountStore
{
    private readonly Lock _lock = new();
    private Dictionary<string, int>? _known;

    private string FilePath => folder.PathOf("known-sockets.txt");

    /// <inheritdoc/>
    public bool TryGet(string fingerprint, out int sockets)
    {
        lock (_lock)
            return Known().TryGetValue(fingerprint, out sockets);
    }

    /// <inheritdoc/>
    public void Set(string fingerprint, int sockets)
    {
        lock (_lock)
        {
            var known = Known();
            known[fingerprint] = sockets;
            try
            {
                DataFolder.WriteAllLines(FilePath, known.Select(k => $"{k.Key}={k.Value}"));
            }
            catch (IOException)
            {
            }
        }
    }

    private Dictionary<string, int> Known()
    {
        if (_known is not null)
            return _known;
        _known = [];
        try
        {
            foreach (var line in DataFolder.ReadAllLines(FilePath))
            {
                var at = line.LastIndexOf('=');
                if (at > 0 && int.TryParse(line[(at + 1)..], out var sockets))
                    _known[line[..at]] = sockets;
            }
        }
        catch (IOException)
        {
        }

        return _known;
    }
}
