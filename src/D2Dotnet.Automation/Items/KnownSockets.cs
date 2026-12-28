using System.Collections.Concurrent;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The socket counts read of items in a shop or on the ground, by what tells an item apart across games (<see cref="RunewordPlanner.Fingerprint"/>):
/// the count of a carried one does not always read. Known while the bot runs.
/// </summary>
public sealed class KnownSockets
{
    private readonly ConcurrentDictionary<string, int> _sockets = new(StringComparer.Ordinal);

    /// <summary>The count read of the item of <paramref name="fingerprint"/>; false when none was.</summary>
    /// <param name="fingerprint">The item's.</param>
    /// <param name="sockets">Its sockets.</param>
    public bool TryGet(string fingerprint, out int sockets) => _sockets.TryGetValue(fingerprint, out sockets);

    /// <summary>The item of <paramref name="fingerprint"/> has <paramref name="sockets"/> sockets.</summary>
    /// <param name="fingerprint">The item's.</param>
    /// <param name="sockets">Its sockets.</param>
    public void Set(string fingerprint, int sockets) => _sockets[fingerprint] = sockets;
}
