using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// Whether there is no point in going back to a level the character was driven home from: monsters stand in it that burn their mana away and that they
/// cannot kill in good time, and they were driven home from the same ones twice in this game; or a pack their skills hurt too little or not at all, the same ones still standing at the next flight; or
/// a named monster whose pack drove them home four times and has lost nobody; or any pack that stands as it did at the third flight, next to nothing of its life gone, unless it is what is left of a named monster's; or a pack that stands round their portal and the waypoint both. A new game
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
    private readonly HashSet<UnitId> _drainers = [];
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
            _stood.Clear();
        }

        _from = (area, at);
    }

    /// <summary>Whether one of a kind was killed in a level in this game (<see cref="TargetBlacklist.WasKilled(AreaId, MonsterId)"/>); null: not known, taken for no.</summary>
    public Func<AreaId, MonsterId, bool>? KilledHere { get; init; }

    /// <summary>
    /// Whether something besides a named monster's pack is under way in this game that a new one would lose (a quest's boss worn down, Baal's waves, the way to Diablo); null: never.
    /// </summary>
    public Func<bool>? FightUnderWay { get; init; }

    /// <summary>Why the character stands in vain in this game (<see cref="Combat.StandInVain.Why"/>); null: they do not.</summary>
    public Func<string?>? InVain { get; init; }

    /// <summary>Whether a boss is under way in this game, which is kept for it then (<see cref="GameWorthKeeping.BossWaits"/>); null: none ever is.</summary>
    public Func<bool>? BossWaits { get; init; }

    /// <summary>How many stand round both ways back, the portal and the waypoint (<see cref="Town.TownPortalService.NoWayBackAmong"/>); null: never any.</summary>
    public Func<int>? NoWayBackAmong { get; init; }

    /// <summary>Counts a flight home out of where the character stands now; why the game is to be left once the character is home, or null when it is not.</summary>
    public string? DrivenHome()
    {
        if (acts.KnownAct is not { } act || player.Player() is not { } me || me.Area.IsTown())
            return null;
        if (InVain?.Invoke() is { } vain)
            return vain;
        // (Or whom they only scratch: a Fire Blast took a hundredth of an Abyss Knight's life, run4479 01:26:51-01:27:04, 30 December 2026.)
        var unhurt = monsters.Enemies(me.Position, About).Where(m => HardlyTouched(m) && (monsters.IsImmune(me, m) || threats.IsBeyond(me, m))).ToList();
        var drainers = unhurt.Where(monsters.DrainsMana).ToList();
        var about = monsters.Enemies(me.Position, About).Count();
        From(me.Area, me.Position, RanPast?.Invoke(me.Area) == true);
        var (drained, held) = (Count(act.Seed, me.Area, Drove(me.ManaPercent ?? 100, drainers.Count, about) ? [.. drainers.Select(m => m.Id)] : []), CountPack(me.Area, MostOfThem(unhurt.Count, about) ? [.. unhurt.Select(m => m.Id)] : [], MercenaryDead?.Invoke() == true));
        var near = monsters.Enemies(me.Position, About).ToList();
        var stands = CountStanding(me.Area, near.ToDictionary(m => m.Id, m => m.LifePercent ?? 100), near.Any(m => m.Type == MonsterType.SuperUnique) && near.Any(m => KilledHere?.Invoke(me.Area, m.Class) == true));
        var among = NoWayBackAmong?.Invoke() ?? 0;
        // (Before the boss's portal keeps the game: there is nothing done in it to lose.)
        if (near.Where(m => m.Type == MonsterType.SuperUnique).MinBy(m => m.Position.DistanceTo(me.Position)) is { } lord
            && CountNamed(lord.Id, lord.LifePercent ?? 100, near.Any(m => KilledHere?.Invoke(me.Area, m.Class) == true)) && FightUnderWay?.Invoke() != true)
            return $"{lord.Class} in {NameWords.Of(me.Area.ToString())} and those about them drove the character home {_flightsFromNamed} times, not one of them dead: a new game draws them other enchantments.";
        if (!drained && !held && !stands && among == 0 || BossWaits?.Invoke() == true)
            return null;
        if (!drained && !held && !stands)
            return $"{among} monsters in {NameWords.Of(me.Area.ToString())}, {near.FirstOrDefault()?.Class} among them, stand round their portal and the waypoint both: a new game draws other monsters.";
        if (!drained && !held)
            return $"{_stood.Count} monsters in {NameWords.Of(me.Area.ToString())}, {near.First(m => _stood.ContainsKey(m.Id)).Class} among them, drove them home {_flightsFromStanding} times and stand as they did: a new game draws other monsters.";
        return drained
            ? $"{drainers[0].Class} in {NameWords.Of(me.Area.ToString())} burn the character's mana and hardly take harm from them, and drove them home {_flights[me.Area]} times: a new game draws other monsters."
            : $"{unhurt.Count} monsters in {NameWords.Of(me.Area.ToString())} that their skills hurt too little or not at all, {unhurt[0].Class} among them, drove them home {_fromPack.Flights} times, the same ones: a new game draws other monsters.";
    }

    /// <summary>Whether one still has nearly all of its life: what the character has truly taken off one goes before what they are reckoned to.</summary>
    // (Five Abyss Knights immune to a trapper's lightning, worn down by the blasts of the dead trip by trip to 29 to 57 %, one of them killed, and the game given up as if nothing
    // hurt them; run4481 02:06:08-02:07:53, 30 December 2026.)
    internal static bool HardlyTouched(Monster monster) => (monster.LifePercent ?? 100) > 100 - Hurt;

    // So much of their mana left says it was not what drove them home.
    private const int ManaLeft = 25;

    /// <summary>Whether those that burn mana are what drove the character home: their mana is all but gone, or at least half of those about are such.</summary>
    // (Thirteen round the portal at Lord De Seis's seal, two of them Storm Casters, and home by the Venom Lords' blows with the mana at 100 %: the game given up for the Storm Casters,
    // twelve minutes of a cleared hall with it; run4496 06:26:58-06:27:07, 30 December 2026.)
    internal static bool Drove(int manaPercent, int drainers, int about) => drainers > 0 && (manaPercent < ManaLeft || MostOfThem(drainers, about));

    /// <summary>Whether <paramref name="some"/> of those about are half of them or more, so that they are what drove the character home.</summary>
    // (Four Storm Casters nothing of a trapper's hurts among thirteen at the Grand Vizier's seal, home twice within 17 s by the blows of nine Doom Knights, and the game given up for the
    // Storm Casters, sixteen minutes of a cleared hall with it; run4512 10:54:08-10:54:33, 30 December 2026.)
    internal static bool MostOfThem(int some, int about) => some * 2 >= about;

    // How often one named monster, nearly whole and with none of its pack dead, drives the character home before the game is given up for another draw.
    // (The High Council magic resistant and enchanted with fire and lightning: nine flights home in seven minutes, none dead, a boss's portal keeping the game each time, and levelling in the end.
    // The game before drew them others, and ten monsters fell in one trip; run4579 08:56-09:03 and run4578 08:47-08:49, 31 December 2026.)
    private const int FlightsFromNamed = 4;

    private UnitId? _named;
    private int _flightsFromNamed;

    /// <summary>Counts a flight from the named monster <paramref name="id"/> with so much of its life left; true at the fourth with none of its pack dead.</summary>
    internal bool CountNamed(UnitId id, int life, bool packThinned)
    {
        _flightsFromNamed = packThinned || life <= 100 - Hurt ? 0 : _named == id ? _flightsFromNamed + 1 : 1;
        _named = id;
        return _flightsFromNamed >= FlightsFromNamed;
    }

    /// <summary>Forgets the flights and the pack of the game before: a monster's id means another in a new one.</summary>
    public void ForgetGame()
    {
        _flights.Clear();
        _drainers.Clear();
        _unhurt.Clear();
        _fromPack = default;
        _stood.Clear();
        _flightsFromStanding = 0;
        _named = null;
        _flightsFromNamed = 0;
    }

    // Those about the character at the first of these flights, with their life in per cent then, and how many flights came since with all of them there.
    private readonly Dictionary<UnitId, int> _stood = new();
    private AreaId _stoodIn;
    private int _flightsFromStanding;

    // The share of their life, on average, that says the fight gets on: the next flight is the first again.
    private const int Hurt = 20;

    /// <summary>Counts a flight from <paramref name="near"/>, each with its life in per cent; true at the third from the same ones, not one gone and next to nothing off them.</summary>
    // (Three Abyss Knights immune to a trapper's lightning, shooting from 17 off: home four times in 70 s with one of them at 60 % and the others whole; run4479
    // 01:25:07-01:26:07, 30 December 2026. One gone, killed or left behind, is a fight that gets on: the count begins anew, so a pack thinned out trip by trip is fought to its end.)
    // (Never what is left of a named one's pack, which every game has at the same place: the High Council worn down to its last three over eight minutes, and all of it whole
    // again in the new game; run4578 08:54:01, 31 December 2026. With none of them dead a new game may well draw them easier: the next one's were magic resistant, nine short flights
    // and none killed; run4579 08:56-09:03.)
    internal bool CountStanding(AreaId area, IReadOnlyDictionary<UnitId, int> near, bool leftOfNamed = false)
    {
        var same = _stoodIn == area && _stood.Count >= Pack && _stood.Keys.All(near.ContainsKey) && _stood.Average(s => s.Value - near[s.Key]) < Hurt;
        if (!same)
        {
            _stoodIn = area;
            _stood.Clear();
            foreach (var (id, life) in near)
                _stood[id] = life;
        }

        _flightsFromStanding = same ? _flightsFromStanding + 1 : 1;
        return !leftOfNamed && near.Count >= Pack && _flightsFromStanding >= FlightsBesideMercenary;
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

    /// <summary>Counts a flight from <paramref name="drainers"/>; true when it is one too many in this game from the same ones: with most of those of the last flight gone, it is the first again.</summary>
    // (Eleven Storm Casters of the Chaos Sanctuary killed in ten minutes, the hall cleared as far as Lord De Seis's seal, and the game given up at the second flight from others of them:
    // run4495 05:58:46-06:13:40, 30 December 2026.)
    internal bool Count(uint seed, AreaId area, IReadOnlyCollection<UnitId> drainers)
    {
        if (_seed != seed)
            ForgetGame();
        _seed = seed;
        if (drainers.Count == 0)
            return false;
        var same = drainers.Count(_drainers.Contains) * 2 >= _drainers.Count;
        _drainers.Clear();
        _drainers.UnionWith(drainers);
        _flights[area] = same ? _flights.GetValueOrDefault(area) + 1 : 1;
        return _flights[area] >= Flights;
    }
}
