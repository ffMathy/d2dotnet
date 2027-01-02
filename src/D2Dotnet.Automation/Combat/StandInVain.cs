using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// How long the character has stood beside monsters that their skills hurt, and not one of them has lost life or died: from where the
/// character stands nothing reaches them, and no time spent there ends it. The game is left for one with others there.
/// </summary>
/// <remarks>The default is one for the whole game played: a trip to town between two such stands does not begin the count again.</remarks>
// (Seven Sand Maggots queued in a tunnel of the Maggot Lair that runs east, where a hammer's way ends in the wall before it comes to them, and none of them following the
// character back: "0 thrown ahead" once a second from 02:25:30 on, twelve potions drunk, home and back to the same place; three trips of 52 to 60 s before it with "met 8,
// killed 0" each; run4642 02:00:52-02:05:34 and run4644 02:25:30-02:28:18, 2 January 2027.)
public sealed class StandInVain
{
    // How long beside them without harm to any says that none comes. (Of no game signal: it is a judgement, as long as a hammer thrower needs to draw them back once and come again.)
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(40);

    // No look for so long: the character was elsewhere, and the time between does not count.
    private static readonly TimeSpan Away = TimeSpan.FromSeconds(20);

    // So near one stands beside the character, and so much of its life gone, in per cent, is harm done to it (less comes and goes as they heal).
    internal const int Beside = 6;
    private const int Harm = 3;

    private readonly Dictionary<UnitId, int> _lives = [];
    private TimeSpan _stood;
    private DateTimeOffset? _looked;
    private uint _experience;

    /// <summary>Whether something is under way in this game that is not to be left for this (a boss worn down); null: never.</summary>
    public Func<bool>? KeepsGame { get; init; }

    /// <summary>Why the game is to be left, once the character has stood in vain for too long; null: it is not.</summary>
    public string? Why { get; private set; }

    /// <summary>Counts one look at those beside the character whom their skills hurt; true when they have stood there in vain for too long.</summary>
    /// <param name="now">The time of the look.</param>
    /// <param name="experience">The character's experience: more of it says that something died.</param>
    /// <param name="beside">Those beside the character that their skills hurt.</param>
    public bool Look(DateTimeOffset now, uint experience, IReadOnlyCollection<Monster> beside)
    {
        ArgumentNullException.ThrowIfNull(beside);
        var since = _looked is { } last && now - last <= Away ? now - last : TimeSpan.Zero;
        _looked = beside.Count > 0 ? now : null;
        // (A boss of the game's own is worn down as slowly as it takes, and is the same in the next game.)
        var harmed = experience != _experience || beside.Any(m => m.Type == MonsterType.SuperUnique)
            || beside.Any(m => _lives.TryGetValue(m.Id, out var was) && was - (m.LifePercent ?? 100) >= Harm);
        _experience = experience;
        if (harmed)
        {
            _lives.Clear();
            _stood = TimeSpan.Zero;
            Why = null;
        }

        foreach (var m in beside)
            _lives.TryAdd(m.Id, m.LifePercent ?? 100);
        if (!harmed)
            _stood += since;
        if (_stood < Most || beside.Count == 0 || KeepsGame?.Invoke() == true)
            return false;
        Why = $"{beside.Count} monsters beside the character, {beside.First().Class} among them, and {_stood.TotalSeconds:F0} s without harm to any: a new game draws other monsters.";
        return true;
    }

    /// <summary>The character got past them: a stand from here on is another.</summary>
    // (Three hops past those in the way in ten seconds, and home for a new game in the middle of them: run4653 04:17:44-04:17:56, 2 January 2027.)
    public void GotPast()
    {
        _lives.Clear();
        (_stood, _looked, Why) = (TimeSpan.Zero, null, null);
    }

    /// <summary>Forgets the stand of the game before.</summary>
    public void ForgetGame() => GotPast();
}
