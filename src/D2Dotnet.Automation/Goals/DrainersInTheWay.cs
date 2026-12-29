using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// Whether there is no point in going back to a level the character was driven home from: monsters stand in it that burn their mana away and that they
/// cannot kill in good time, and they were driven home from them twice in this game; or a pack none of their skills hurts, the same ones still standing at the next flight. A new game
/// draws other kinds for the level.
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

    // As many of those no skill of theirs hurts make a pack, and how often the same one drives them home before the game is given up, with their mercenary alive to kill some.
    // (A unique Dune Beast with an aura and its pack in the Palace Cellar in Hell, immune to lightning, half as fast again as the character and all about their portal: home four times in
    // two and a half minutes, not one killed, the mercenary brought back for 27,555 gold and dead again 43 s later; run4439 15:15:48-15:17:58, 29 December 2026.)
    private const int Pack = 3;
    private const int FlightsBesideMercenary = 3;

    private readonly HashSet<UnitId> _unhurt = [];
    private (AreaId Area, int Flights) _fromPack;

    /// <summary>Whether the character's mercenary is dead, who alone could kill what their skills do not hurt; null: taken for alive.</summary>
    public Func<bool>? MercenaryDead { get; init; }

    /// <summary>Whether the character runs past what stands in a level (<see cref="Town.PortalTracker.WasRunPast"/>): a flight from farther on there begins the count anew; null: never.</summary>
    // (Home twice from the Spider Forest, run past, at two places of the way to the Great Marsh, and the way so far given up with the game; run4442 16:30:48-16:32:13, 29 December 2026.)
    public Func<AreaId, bool>? RanPast { get; init; }

    // As far from the last flight as counts for having got on.
    private const int GotOn = 40;

    private (AreaId Area, Point At)? _from;

    /// <summary>Notes where a flight began: one on a run that has got on since the last makes that one no longer count.</summary>
    internal void From(AreaId area, Point at, bool ranPast)
    {
        if (ranPast && _from is { } last && last.Area == area && last.At.DistanceTo(at) > GotOn)
        {
            _flights.Remove(area);
            _fromPack = default;
        }

        _from = (area, at);
    }

    /// <summary>Whether a boss is under way in this game, which is kept for it then (<see cref="GameWorthKeeping.BossWaits"/>); null: none ever is.</summary>
    public Func<bool>? BossWaits { get; init; }

    /// <summary>Counts a flight home out of where the character stands now; why the game is to be left once the character is home, or null when it is not.</summary>
    public string? DrivenHome()
    {
        if (acts.KnownAct is not { } act || player.Player() is not { } me || me.Area.IsTown())
            return null;
        var drainers = monsters.Enemies(me.Position, About).Where(m => monsters.DrainsMana(m) && (monsters.IsImmune(me, m) || threats.IsBeyond(me, m))).Select(m => m.Class).ToList();
        var unhurt = monsters.Enemies(me.Position, About).Where(m => monsters.IsImmune(me, m)).ToList();
        From(me.Area, me.Position, RanPast?.Invoke(me.Area) == true);
        var (drained, held) = (Count(act.Seed, me.Area, drainers), CountPack(me.Area, [.. unhurt.Select(m => m.Id)], MercenaryDead?.Invoke() == true));
        if (!drained && !held || BossWaits?.Invoke() == true)
            return null;
        return drained
            ? $"{NameWords.Of(drainers[0].ToString())} in {NameWords.Of(me.Area.ToString())} burn the character's mana and hardly take harm from them, and drove them home {_flights[me.Area]} times: a new game draws other monsters."
            : $"{unhurt.Count} monsters in {NameWords.Of(me.Area.ToString())} that none of their skills hurts, {NameWords.Of(unhurt[0].Class.ToString())} among them, drove them home {_fromPack.Flights} times, the same ones: a new game draws other monsters.";
    }

    /// <summary>Forgets the flights and the pack of the game before: a monster's id means another in a new one.</summary>
    public void ForgetGame()
    {
        _flights.Clear();
        _unhurt.Clear();
        _fromPack = default;
    }

    /// <summary>Counts a flight from a pack none of their skills hurts (after <see cref="Count"/>, which forgets another game's); true when the same one drove them home once too often.</summary>
    internal bool CountPack(AreaId area, IReadOnlyCollection<UnitId> unhurt, bool mercenaryDead)
    {
        if (unhurt.Count < Pack)
            return false;
        var same = _fromPack.Area == area && unhurt.Count(_unhurt.Contains) >= Pack;
        _fromPack = (area, same ? _fromPack.Flights + 1 : 1);
        _unhurt.Clear();
        _unhurt.UnionWith(unhurt);
        return _fromPack.Flights >= (mercenaryDead ? Flights : FlightsBesideMercenary);
    }

    /// <summary>Counts a flight from <paramref name="drainers"/>; true when it is one too many in this game.</summary>
    internal bool Count(uint seed, AreaId area, IReadOnlyCollection<MonsterId> drainers)
    {
        if (_seed != seed)
            ForgetGame();
        _seed = seed;
        if (drainers.Count == 0)
            return false;
        _flights[area] = _flights.GetValueOrDefault(area) + 1;
        return _flights[area] >= Flights;
    }
}
