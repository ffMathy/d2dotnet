using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// What their repairs cost, as the smith has charged them: the gold kept back from potions and bases for the next one.
/// </summary>
/// <remarks>
/// No guide has the game's formula (it goes by the item, its quality and its sockets: maxroll.gg's durability page,
/// wikiwiki.jp's repair cost data), so the most a repair of everything the character wore has cost is remembered for each character while the bot runs, and
/// kept back. A character none has been seen for keeps nothing back: the smith repairs as far as the gold goes. (A fixed
/// 3,000 kept a new Barbarian of 2,823 gold from buying any potion, run3653 19:06:28, 19 December 2026.)
/// </remarks>
public sealed class RepairCosts
{
    private readonly HeartbeatPlayer _player;
    private readonly Dictionary<string, int> _most = [];
    private readonly Lock _lock = new();

    /// <summary>Their repairs' costs, none known yet.</summary>
    /// <param name="player">Whose they are.</param>
    public RepairCosts(HeartbeatPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _player = player;
    }

    /// <summary>The gold to keep for their next repair: the most a repair of theirs has cost (0 before the first).</summary>
    public int Reserve()
    {
        var character = _player.Player().Name ?? "";
        lock (_lock)
            return _most.GetValueOrDefault(character);
    }

    /// <summary>A repair of what the character wears cost <paramref name="gold"/>: the reserve is at least that from now on.</summary>
    /// <param name="gold">What the smith took.</param>
    public void Paid(int gold)
    {
        var character = _player.Player().Name ?? "";
        lock (_lock)
            _most[character] = Math.Max(gold, _most.GetValueOrDefault(character));
    }
}
