using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The pieces the game would not let them or their mercenary wear: not tried again until the one who tried has gained a level,
/// in no game after it either. (What a rare's or crafted item's affixes ask is not always read from it, and unit ids are
/// new in each game: the same piece was tried on at the first visit of every one.)
/// </summary>
/// <remarks>
/// Remembered for each character while the bot runs, by what tells an item apart across
/// games (<see cref="RunewordPlanner.Fingerprint"/>). Asked for any level: one refused at 64 may be planned for 65.
/// </remarks>
public sealed class RefusedGear
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<Refusal>> _kept = [];

    /// <summary>The game would not let <paramref name="who"/> wear the piece at the level.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="who">Them or their mercenary, in one word.</param>
    /// <param name="level">The level of who tried.</param>
    /// <param name="piece">The piece.</param>
    public void Add(string character, string who, int level, Item piece)
    {
        ArgumentNullException.ThrowIfNull(who);
        ArgumentNullException.ThrowIfNull(piece);
        lock (_lock)
        {
            var kept = Of(character);
            // (Those of the levels before are over.)
            kept.RemoveAll(r => r.Who == who && (r.Level < level || r.Item == RunewordPlanner.Fingerprint(piece)));
            kept.Add(new Refusal(who, level, piece.Class, RunewordPlanner.Fingerprint(piece)));
        }
    }

    /// <summary>True for a piece refused at the level or above it.</summary>
    /// <param name="character">The character's name.</param>
    /// <param name="who">Them or their mercenary, as it was added.</param>
    /// <param name="level">The level asked about.</param>
    /// <param name="piece">The piece.</param>
    public bool Holds(string character, string who, int level, Item piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        lock (_lock)
        {
            string? item = null;
            foreach (var refusal in Of(character))
            {
                if (refusal.Who == who && refusal.Level >= level && refusal.Class == piece.Class && refusal.Item == (item ??= RunewordPlanner.Fingerprint(piece)))
                    return true;
            }

            return false;
        }
    }

    private List<Refusal> Of(string character) => _kept.TryGetValue(character, out var kept) ? kept : _kept[character] = [];

    private sealed record Refusal(string Who, int Level, ItemId Class, string Item);
}
