using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// What of the bag lies in the stash for a while, to be carried again: each by what tells it apart across games (RunewordPlanner.Fingerprint; a new game gives other unit
// ids), once for each of two alike. Known while the bot runs: after a restart what is wanted in the bag is weighed anew.
internal sealed class ParkedInStash
{
    private readonly Dictionary<string, List<string>> _parked = [];

    // (Asked by their play and by the overlay's thread.)
    private readonly Lock _lock = new();

    // What of theirs is parked.
    public IReadOnlyList<string> Of(string character)
    {
        lock (_lock)
            return [.. Read(character)];
    }

    public void Add(string character, Item item)
    {
        lock (_lock)
            Read(character).Add(RunewordPlanner.Fingerprint(item));
    }

    // One such item is parked no more.
    public void Remove(string character, string item)
    {
        lock (_lock)
            Read(character).Remove(item);
    }

    private List<string> Read(string character) => _parked.TryGetValue(character, out var items) ? items : _parked[character] = [];
}
