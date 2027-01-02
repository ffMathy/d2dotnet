using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 34 of the architecture's migration: the monsters the fight gave up on (Bot._givenUp, GivenUp) and the kinds given up on
// unhurt in an area (Bot._unhurtGiveUps, Hopeless), moved verbatim with their comments, as the clear of an area and the
// threats on the way ask them before the fight loop (stage 35) moves. The writes the fight made in place are
// GiveUp, NoteUnhurt and NoteKilled. The times are the clock's (the system's in the bot, so the same as DateTime.UtcNow).

/// <summary>The monsters given up on for a while, and the kinds left alone in an area after three unhurt give-ups.</summary>
public sealed class TargetBlacklist
{
    private readonly TimeProvider _time;

    // Monsters given up on, left alone until the time: picked again at once, they eat the same 30 seconds again.
    private readonly Dictionary<UnitId, DateTime> _givenUp = [];

    // Those of them given up on for want of a shot: had again once they stand beside the character.
    private readonly HashSet<UnitId> _noShot = [];

    // Kinds of monster given up on unhurt three times in an area, none of them killed there since (Tal Rasha's black locusts, young rock worms: no shot at
    // them, 5 to 14 s stood at each while the next one was picked): left alone there for the rest of the game.
    private readonly Dictionary<(AreaId, MonsterId), int> _unhurtGiveUps = [];

    // Kinds of monster their fights killed in an area this game: a boss's corpse is gone from the unit table once the character is away
    // (Diablo killed on the way round the seals, then waited for at the star 4 minutes; run3782, 14:21, 21 December 2026).
    private readonly HashSet<(AreaId, MonsterId)> _killed = [];

    // The super uniques among them, by their row: another of the kind killed is not them (the Infector of Souls killed in an ordinary
    // fight at 20:28:04, their seal's quest looking for them until it left the game at 20:49:23; run3871, 22 December 2026).
    private readonly HashSet<int> _superUniquesKilled = [];

    // Those the character left a fight with that had taken next to nothing from them.
    private readonly HashSet<UnitId> _inVain = [];

    /// <summary>A blacklist timed by <paramref name="clock"/>.</summary>
    public TargetBlacklist(IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _time = clock.Time;
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>A new game: its unit ids are other monsters, its areas other maps (and perhaps another difficulty).</summary>
    public void ForgetGame()
    {
        _givenUp.Clear();
        _noShot.Clear();
        _inVain.Clear();
        _struck.Clear();
        _unhurtGiveUps.Clear();
        _killed.Clear();
        _superUniquesKilled.Clear();
    }

    /// <summary>True when one of <paramref name="kind"/> was killed in <paramref name="area"/> by their fights in this game.</summary>
    public bool WasKilled(AreaId area, MonsterId kind) => _killed.Contains((area, kind));

    /// <summary>True when the super unique of the row <paramref name="superUnique"/> (superuniques.txt) was killed near them in this game.</summary>
    public bool WasKilled(int superUnique) => _superUniquesKilled.Contains(superUnique);

    /// <summary>True for one that ran off and is not back (null: none is known of).</summary>
    public Func<UnitId, bool>? RanOff { get; init; }

    /// <summary>True for one their shots go through where it is, hidden under the water or the ground (null: none is known of).</summary>
    public Func<UnitId, bool>? Hidden { get; init; }

    /// <summary>True for one behind a door that is being opened to get at it (null: none is known of).</summary>
    public Func<UnitId, bool>? ShutOff { get; init; }

    /// <summary>True for one that stands beside the character now (null: not known, and a time given up for want of a shot runs out).</summary>
    public Func<UnitId, bool>? Beside { get; init; }

    /// <summary>True while the monster is given up on, away out of their reach, hidden, or behind a door being opened.</summary>
    public bool GivenUp(UnitId id) => _givenUp.TryGetValue(id, out var until) && Now() < until && !(_noShot.Contains(id) && Beside?.Invoke(id) == true) || RanOff?.Invoke(id) == true || Hidden?.Invoke(id) == true || ShutOff?.Invoke(id) == true;

    // Which of the reasons of GivenUp holds, for the log.
    internal string WhyGivenUp(UnitId id) => RanOff?.Invoke(id) == true ? "ran off" : Hidden?.Invoke(id) == true ? "shots fly through it" : ShutOff?.Invoke(id) == true ? "behind a door"
        : _noShot.Contains(id) ? "given up, no shot" : "given up";

    /// <summary>True for a plain monster whose kind was given up on unhurt three times in their area.</summary>
    public bool Hopeless(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        return monster.Type is MonsterType.Normal or MonsterType.Minion
               && _unhurtGiveUps.TryGetValue((player.Area, monster.Class), out var times) && times >= 3;
    }

    /// <summary>Notes that the character had to leave a fight with the monster that had taken next to nothing from it.</summary>
    /// <param name="id">The monster.</param>
    public void NoteInVain(UnitId id) => _inVain.Add(id);

    /// <summary>True for one the character had to leave a fight with in this game that had taken next to nothing from it: no reason to leave it alone, but one to run past it.</summary>
    /// <param name="id">The monster.</param>
    public bool WasInVain(UnitId id) => _inVain.Contains(id);

    /// <summary>Gives up on the monster for <paramref name="time"/> (the fight's minute).</summary>
    public void GiveUp(UnitId id, TimeSpan time)
    {
        _givenUp[id] = Now().Add(time);
        _noShot.Remove(id);
    }

    /// <summary>Gives up on the monster for want of a shot at it: for <paramref name="time"/>, or until it stands beside the character.</summary>
    /// <param name="id">The monster.</param>
    /// <param name="time">How long at the most.</param>
    public void GiveUpWithoutShot(UnitId id, TimeSpan time)
    {
        GiveUp(id, time);
        _noShot.Add(id);
    }

    /// <summary>The monster is no longer given up on: the character goes to it from another side.</summary>
    // (One that ran off too: a Fallen of the Den of Evil in plain sight at 15 or so, passed by with full mana as "away", the Den not
    // done for it, run3893 07:32:01, 23 December 2026.)
    public void TakeUpAgain(UnitId id)
    {
        _givenUp.Remove(id);
        _noShot.Remove(id);
        GoneAfter?.Invoke(id);
    }

    // How often each was taken up again for striking the character, and the most it is: one that nothing kills does not hold the character for good.
    private readonly Dictionary<UnitId, int> _struck = [];
    private const int MostStruck = 3;

    /// <summary>Takes up again one given up on that strikes the character with nothing else to fight; false when it is not given up on, or was taken up so three times already.</summary>
    internal bool TakeUpForStriking(UnitId id)
    {
        if (!_givenUp.TryGetValue(id, out var until) || Now() >= until || _struck.GetValueOrDefault(id) >= MostStruck)
            return false;
        _struck[id] = _struck.GetValueOrDefault(id) + 1;
        TakeUpAgain(id);
        return !GivenUp(id);
    }

    /// <summary>Tells who keeps those that ran off that one is gone after again (null: nobody does).</summary>
    public Action<UnitId>? GoneAfter { get; init; }

    /// <summary>Notes a give-up on one of the kind that left it unhurt; the times so far in the area.</summary>
    public int NoteUnhurt(AreaId area, MonsterId kind)
    {
        var key = (area, kind);
        return _unhurtGiveUps[key] = _unhurtGiveUps.GetValueOrDefault(key) + 1;
    }

    /// <summary><paramref name="monster"/> killed in the area: its kind can be hit here, and a super unique is known to be dead. Nor is it given up on any more: raised again, it is fought.</summary>
    // (A cold mage of Baal's second wave, given up on for want of a shot, killed, and raised by the mummies within a second: the character stood 8 s by it, 10 to 16 off, five times in two
    // minutes; run4694 16:42:14-16:43:41, 2 January 2027.)
    public void NoteKilled(AreaId area, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        NoteKilled(area, monster.Class);
        TakeUpAgain(monster.Id);
        if (monster.SuperUniqueId is { } superUnique)
            NoteKilled(superUnique);
    }

    /// <summary>The super unique of the row <paramref name="superUnique"/> died, whoever killed them.</summary>
    public void NoteKilled(int superUnique) => _superUniquesKilled.Add(superUnique);

    /// <summary>One of the kind killed in the area: it can be hit here after all.</summary>
    public void NoteKilled(AreaId area, MonsterId kind)
    {
        _unhurtGiveUps.Remove((area, kind));
        _killed.Add((area, kind));
    }
}
