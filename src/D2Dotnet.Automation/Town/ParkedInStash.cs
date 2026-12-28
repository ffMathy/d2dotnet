using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// What of the bag lies in the stash for a while, to be carried again: each by what tells it apart across games (RunewordPlanner.Fingerprint; a new game gives other unit
// ids), once for each of two alike. Kept in parked-<character>.txt: the bot may be started again before it is taken back.
// (Kept in memory alone, three charms and 49 of the character's life stayed in the stash from a restart on, two fights with the Ancients of Hell long, and one of those was
// lost by some hundred life; run4267 17:53:00 to run4268 18:03:45, 27 December 2026.)
internal sealed class ParkedInStash(DataFolder? folder)
{
    private (string Of, List<string> Items)? _known;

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
        {
            Read(character).Add(RunewordPlanner.Fingerprint(item));
            Save(character);
        }
    }

    // One such item is parked no more.
    public void Remove(string character, string item)
    {
        lock (_lock)
        {
            if (Read(character).Remove(item))
                Save(character);
        }
    }

    private List<string> Read(string character)
    {
        if (_known is { } known && known.Of == character)
            return known.Items;
        List<string> items = [];
        try
        {
            if (folder is not null)
                items.AddRange(DataFolder.ReadAllLines(PathOf(folder, character)).Where(l => l.Length > 0));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Unreadable: as none.)
        }

        _known = (character, items);
        return items;
    }

    private void Save(string character)
    {
        try
        {
            if (folder is not null)
                DataFolder.WriteAllLines(PathOf(folder, character), Read(character));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Known for this run alone.)
        }
    }

    private static string PathOf(DataFolder folder, string character) => folder.PathOf(StoreKey.ForCharacter("parked", character), ".txt");
}
