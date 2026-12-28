using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// Whether there is no point in going back to a level the character was driven home from: monsters stand in it that burn their mana away and that they
/// cannot kill in good time, and they were driven home from them twice in this game. A new game draws other kinds for the level.
/// </summary>
/// <remarks>Goes by flights that happened, never by what a level may hold; a game with a boss under way is kept.</remarks>
// (A wind Druid among Dark Shapes in Hell's Flayer Dungeon: immune to physical damage, and each blow burns 200 to 300 of the character's 448 mana. Home and
// back five times in ten minutes to the same ones, the mercenary dead three times; run4340 11:52:00-12:03:38, 28 December 2026. Three of eight
// kinds are drawn for that level in each game.)
public sealed class DrainersInTheWay(HeartbeatPlayer player, MonsterQueries monsters, IThreatAssessment threats, IActMap acts)
{
    // How far about the character one counts, and how often they are driven home before the game is given up.
    private const int About = 20;
    private const int Flights = 2;

    private readonly Dictionary<AreaId, int> _flights = [];
    private uint? _seed;

    /// <summary>Whether a boss is under way in this game, which is kept for it then (<see cref="GameWorthKeeping.BossWaits"/>); null: none ever is.</summary>
    public Func<bool>? BossWaits { get; init; }

    /// <summary>Counts a flight home out of where the character stands now; why the game is to be left once the character is home, or null when it is not.</summary>
    public string? DrivenHome()
    {
        if (acts.KnownAct is not { } act || player.Player() is not { } me || me.Area.IsTown())
            return null;
        var drainers = monsters.Enemies(me.Position, About).Where(m => monsters.DrainsMana(m) && (monsters.IsImmune(me, m) || threats.IsBeyond(me, m))).Select(m => m.Class).ToList();
        return Count(act.Seed, me.Area, drainers) && BossWaits?.Invoke() != true
            ? $"{NameWords.Of(drainers[0].ToString())} in {NameWords.Of(me.Area.ToString())} burn the character's mana and hardly take harm from them, and drove them home {_flights[me.Area]} times: a new game draws other monsters."
            : null;
    }

    /// <summary>Counts a flight from <paramref name="drainers"/>; true when it is one too many in this game.</summary>
    internal bool Count(uint seed, AreaId area, IReadOnlyCollection<MonsterId> drainers)
    {
        if (_seed != seed)
            _flights.Clear();
        _seed = seed;
        if (drainers.Count == 0)
            return false;
        _flights[area] = _flights.GetValueOrDefault(area) + 1;
        return _flights[area] >= Flights;
    }
}
