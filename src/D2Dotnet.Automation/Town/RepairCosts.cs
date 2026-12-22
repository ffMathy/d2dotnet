using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// What their repairs cost, as the smith has charged them: the gold kept back from potions and bases for the next one.
/// </summary>
/// <remarks>
/// No guide has the game's formula (it goes by the item, its quality and its sockets: maxroll.gg's durability page,
/// wikiwiki.jp's repair cost data), so the most a repair of everything the character wore has cost is kept, with the character, and
/// kept back. A character none has been seen for keeps nothing back: the smith repairs as far as the gold goes. (A fixed
/// 3,000 kept a new Barbarian of 2,823 gold from buying any potion, run3653 19:06:28, 19 December 2026.)
/// </remarks>
public sealed class RepairCosts
{
    private readonly HeartbeatPlayer _player;
    private readonly DataFolder? _folder;
    private readonly Dictionary<string, int> _most = [];
    private readonly Lock _lock = new();

    /// <summary>Their repairs' costs, kept in <paramref name="folder"/> (none: for this run only).</summary>
    /// <param name="player">Whose they are.</param>
    /// <param name="folder">Where they are kept between runs.</param>
    public RepairCosts(HeartbeatPlayer player, DataFolder? folder = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        (_player, _folder) = (player, folder);
    }

    /// <summary>The gold to keep for their next repair: the most a repair of theirs has cost (0 before the first).</summary>
    public int Reserve()
    {
        var character = _player.Player().Name ?? "";
        lock (_lock)
            return Most(character);
    }

    /// <summary>A repair of what the character wears cost <paramref name="gold"/>: the reserve is at least that from now on.</summary>
    /// <param name="gold">What the smith took.</param>
    public void Paid(int gold)
    {
        var character = _player.Player().Name ?? "";
        lock (_lock)
        {
            if (gold <= Most(character))
                return;
            _most[character] = gold;
            if (_folder is null || character.Length == 0)
                return;
            try
            {
                DataFolder.WriteAllLines(_folder.PathOf(StoreKey.ForCharacter("repair-cost", character), ".txt"), [$"{gold}"]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // (Kept for this run only.)
            }
        }
    }

    private int Most(string character)
    {
        if (_most.TryGetValue(character, out var most))
            return most;
        most = 0;
        if (_folder is not null && character.Length > 0)
        {
            try
            {
                var file = _folder.PathOf(StoreKey.ForCharacter("repair-cost", character), ".txt");
                if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out var kept))
                    most = kept;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // (Nothing kept is read: it is learned again.)
            }
        }

        _most[character] = most;
        return most;
    }
}
