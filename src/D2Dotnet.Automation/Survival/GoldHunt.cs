using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>What the time of a hunt for gold goes to.</summary>
public enum HuntWork
{
    /// <summary>The way between the rooms and to the levels: what is none of the others.</summary>
    Walking,

    /// <summary>Fights.</summary>
    Fighting,

    /// <summary>Items and gold picked up.</summary>
    PickingUp,

    /// <summary>Chests gone to and opened.</summary>
    Chests,

    /// <summary>Home to sell, and the new game.</summary>
    Town,
}

/// <summary>The numbers of a <see cref="GoldHunt"/>.</summary>
/// <remarks>
/// (Runs 2600 to 2697, Nightmare: 184 magic items sold for 2,281 each in the middle, 18 rare ones for 4,444; a pick-up took
/// 4.3 s and a trip home 42 s for four items, 56 of 60 trips made for a magic one, lately one a trip. So a magic one pays
/// while the bag has room for it, and not once it costs a trip of its own. In Hell 508 of them sold for 6,743 each, a trip took some 45 s
/// and the hunts brought 2,000 to 7,000 gold a minute: there one pays for its trip; 204 runs, 26 to 29 December 2026.)
/// </remarks>
public sealed record GoldHuntOptions
{
    /// <summary>How long into the hunt magic items are still picked up to sell (the user's rule: not all hunt long).</summary>
    public TimeSpan MagicFor { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// A hunt for gold as it goes: how long it has been on, what was taken and passed by, what the time went to, and whether
/// magic items are still worth their pick-up.
/// </summary>
public sealed class GoldHunt
{
    private readonly TimeProvider _time;
    private readonly Stack<HuntWork> _works = new();
    private readonly Dictionary<HuntWork, TimeSpan> _spent = [];
    private readonly HashSet<UnitId> _seen = [];
    private readonly HashSet<UnitId> _killed = [];
    private readonly Dictionary<UnitId, MonsterId> _leaders = []; // the champions and uniques seen, by what they are
    private readonly List<MonsterId> _leftBefore = []; // those left in the games before this one in the round
    private DateTimeOffset _since;
    private TimeSpan _before;
    private DateTimeOffset _roundAt;

    /// <summary>A hunt on <paramref name="clock"/>'s time.</summary>
    public GoldHunt(IGameClock clock, GoldHuntOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _time = clock.Time;
        Options = options ?? new GoldHuntOptions();
    }

    /// <summary>The numbers it goes by.</summary>
    public GoldHuntOptions Options { get; }

    /// <summary>The game's difficulty, by which magic items sell for more or less than a trip home costs; null: not known, less.</summary>
    public Func<Difficulty?>? Difficulty { get; init; }

    /// <summary>True during a round of a hunt.</summary>
    public bool On { get; private set; }

    /// <summary>The champions killed this round.</summary>
    public int Champions { get; private set; }

    /// <summary>The uniques and super uniques killed this round.</summary>
    public int Uniques { get; private set; }

    /// <summary>The others killed this round.</summary>
    public int Others { get; private set; }

    /// <summary>The chests opened this round.</summary>
    public int Chests { get; private set; }

    /// <summary>The normal monsters and minions seen this round and left alone.</summary>
    public int Passed => _passedBefore + _seen.Count(m => !_killed.Contains(m));

    // Those of the games before this one in the round (a death, a game left): a unit id is another unit in the next.
    private int _passedBefore;

    /// <summary>Another game was entered: its unit ids are other monsters; the tally goes on.</summary>
    public void ForgetGame()
    {
        _passedBefore = Passed;
        _leftBefore.AddRange(LeftNow());
        _leaders.Clear();
        _seen.Clear();
        _killed.Clear();
        _emptied.Clear();
    }

    private readonly HashSet<AreaId> _emptied = [];

    /// <summary>Notes that this level was hunted through to its end: its chests are open and its leaders dead until the next game.</summary>
    /// <param name="area">The level.</param>
    public void Empty(AreaId area) => _emptied.Add(area);

    /// <summary>Whether this level was hunted through to its end in this game.</summary>
    /// <param name="area">The level.</param>
    public bool IsEmpty(AreaId area) => _emptied.Contains(area);

    /// <summary>True once it was said this hunt that magic items are left lying (said once).</summary>
    public bool SaidNoMagic { get; set; }

    /// <summary>How long the hunt has been on, all its rounds together.</summary>
    public TimeSpan Lasted => _before + (On ? _time.GetUtcNow() - _roundAt : TimeSpan.Zero);

    /// <summary>A round begins: its tally from nought; the hunt's time goes on from the rounds before it.</summary>
    public void BeginRound()
    {
        (On, Champions, Uniques, Others, Chests) = (true, 0, 0, 0, 0);
        _passedBefore = 0;
        _works.Clear();
        _spent.Clear();
        _leaders.Clear();
        _leftBefore.Clear();
        _seen.Clear();
        _killed.Clear();
        _since = _roundAt = _time.GetUtcNow();
    }

    /// <summary>The round is over; the tally stays to be read.</summary>
    public void EndRound()
    {
        if (!On)
            return;
        Count();
        _before += _time.GetUtcNow() - _roundAt;
        On = false;
    }

    // Which kinds the rounds were broken off over and when, and the last kind fought. Kept over the games: the same map has the same kinds.
    private readonly List<(MonsterId Kind, DateTimeOffset At)> _drivenOut = [];
    private (MonsterId Kind, DateTimeOffset At)? _fought;

    // How long after a fight a round's end is that fight's doing, how often a kind does it before it is let be, and for how long.
    private static readonly TimeSpan OfTheFight = TimeSpan.FromSeconds(10), LetBeFor = TimeSpan.FromHours(1);
    private const int DrivenOutTwice = 2;

    /// <summary>A fight with <paramref name="monster"/>, until the returned is disposed of, however it ends.</summary>
    internal IDisposable Fight(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return new Fighting(this, monster.Class);
    }

    private sealed class Fighting(GoldHunt hunt, MonsterId kind) : IDisposable
    {
        public void Dispose()
        {
            if (hunt.On)
                hunt._fought = (kind, hunt._time.GetUtcNow());
        }
    }

    /// <summary>The round was broken off, by going home or by leaving the game: noted against those the character fought just then.</summary>
    /// <returns>The kind, when it has now done so often enough to be let be; else null.</returns>
    internal MonsterId? BrokenOff()
    {
        var now = _time.GetUtcNow();
        if (_fought is not { } last || now - last.At > OfTheFight)
            return null;
        _fought = null;
        var before = LetsBe(last.Kind);
        _drivenOut.Add((last.Kind, now));
        return !before && LetsBe(last.Kind) ? last.Kind : null;
    }

    /// <summary>
    /// Whether the champions and uniques of <paramref name="kind"/> are not gone after in a hunt for gold: they broke off two rounds within the hour, and
    /// none of them was killed since. Those that come at the character are fought as ever.
    /// </summary>
    // (Of 31 hunts of the Jail in Hell broken off, 12 by Bone Archers and 7 by Pitspawn Fouldog, the same map with the same kinds gone after first in each new
    // game: runs 4190 to 4226, 27 December 2026.)
    internal bool LetsBe(MonsterId kind)
    {
        var now = _time.GetUtcNow();
        _drivenOut.RemoveAll(d => now - d.At > LetBeFor);
        return _drivenOut.Count(d => d.Kind == kind) >= DrivenOutTwice;
    }

    /// <summary>Whether a monster takes next to nothing from the character, only what an attack kept in reserve does; null: who is not immune is hurt.</summary>
    public Func<MainPlayer, Monster, bool>? LittleHurt { get; init; }

    /// <summary>Whether a hunt under way does not go after <paramref name="monster"/>: its kind drove the character out of the last hunts, or the character scarcely hurts it.</summary>
    // (Pitspawn Fouldog and the Tainted, whom the traps do nothing to, gone to for gold: 34 s of Fire Blasts killed none, the mercenary died there, 41,070 gold to have back, and
    // the round brought 1,960; run4464 22:07:28-22:08:10, 29 December 2026. LetsBe knows of them only after two such rounds, and not after a restart.)
    public bool PassesBy(MainPlayer me, Monster monster) => On && (LetsBe(monster.Class) || LittleHurt?.Invoke(me, monster) == true);

    /// <summary>The hunt is over (the gold is there): the next one starts anew.</summary>
    public void Done() => (_before, SaidNoMagic) = (TimeSpan.Zero, false);

    /// <summary>The time from now until the returned is disposed of goes to <paramref name="work"/> (what is done within it apart).</summary>
    public IDisposable Doing(HuntWork work)
    {
        Count();
        _works.Push(work);
        return new Work(this);
    }

    /// <summary>A monster the character fought is dead.</summary>
    public void Killed(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        if (!On || !_killed.Add(monster.Id))
            return;
        if (Combat.Engagement.IsPrize(monster))
            _drivenOut.RemoveAll(d => d.Kind == monster.Class);
        if (monster.Type == MonsterType.Champion)
            Champions++;
        else if (monster.Type is MonsterType.Unique or MonsterType.SuperUnique)
            Uniques++;
        else
            Others++;
    }

    /// <summary>A chest the character opened.</summary>
    public void Opened()
    {
        if (On)
            Chests++;
    }

    /// <summary>The monsters round them at a step of the way.</summary>
    public void Seen(IEnumerable<Monster> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        if (On)
            _seen.UnionWith(monsters.Where(m => m.Type is MonsterType.Normal or MonsterType.Minion).Select(m => m.Id));
    }

    /// <summary>The champions and uniques in sight, however far off: those not killed by the round's end are told in its <see cref="Summary"/>.</summary>
    // (A round of 32 rooms in the Jail took none, and nothing told whether it had none or they were left, as those immune to the character's skills are;
    // run4203 01:25:42-01:28:10, 27 December 2026.)
    internal void SeenLeaders(IEnumerable<Monster> monsters)
    {
        if (!On)
            return;
        foreach (var leader in monsters.Where(Combat.Engagement.IsPrize))
            _leaders[leader.Id] = leader.Class;
    }

    private IEnumerable<MonsterId> LeftNow() => _leaders.Where(l => !_killed.Contains(l.Key)).Select(l => l.Value);

    /// <summary>
    /// Why magic items are left lying now, in a player's words; null while they are still taken: outside a hunt, and in its
    /// first part (<see cref="GoldHuntOptions.MagicFor"/>) while the bag has room for it, or in Hell, where one sells for more than the trip home costs.
    /// </summary>
    /// <param name="fits">Whether the one found fits in the bag.</param>
    // (Asked of the find itself: a place of 2 by 3 beside the free block was asked for before, and a glove was left lying for it with 20
    // cells free; run3907 10:06:54, 23 December 2026.)
    public string? WhyNoMagic(bool fits)
    {
        return !On ? null
            : Lasted >= Options.MagicFor ? $"{Options.MagicFor.TotalMinutes:0} minutes into the hunt"
            : !fits && Difficulty?.Invoke() is not D2Dotnet.Difficulty.Hell ? "the bag is nearly full"
            : null;
    }

    /// <summary>The round in one line: the gold a minute, what was taken and passed by, and what the time went to.</summary>
    /// <param name="earned">The gold it brought.</param>
    public string Summary(int earned)
    {
        var minutes = _spent.Values.Aggregate(TimeSpan.Zero, (a, b) => a + b).TotalMinutes;
        string Spent(HuntWork work) => $"{_spent.GetValueOrDefault(work).TotalSeconds:F0} s";
        var left = _leftBefore.Concat(LeftNow()).GroupBy(m => m).Select(g => $"{g.Count()} {g.Key}").ToList();
        return $"{earned:N0} gold in {minutes:F1} minutes, {(minutes > 0 ? earned / minutes : 0):N0} a minute: {Champions} champions, {Uniques} uniques and {Chests} chests taken, "
               + $"{Others} others killed and {Passed} passed by{(left.Count > 0 ? $", champions and uniques seen and left: {string.Join(", ", left)}" : "")}; {Spent(HuntWork.Fighting)} fighting, {Spent(HuntWork.PickingUp)} picking up, {Spent(HuntWork.Chests)} at chests, "
               + $"{Spent(HuntWork.Town)} in town, {Spent(HuntWork.Walking)} on the way.";
    }

    private void Count()
    {
        var now = _time.GetUtcNow();
        if (On)
        {
            var work = _works.Count > 0 ? _works.Peek() : HuntWork.Walking;
            _spent[work] = _spent.GetValueOrDefault(work) + (now - _since);
        }

        _since = now;
    }

    private sealed class Work(GoldHunt hunt) : IDisposable
    {
        private bool _over;

        public void Dispose()
        {
            if (_over)
                return;
            _over = true;
            hunt.Count();
            hunt._works.TryPop(out _);
        }
    }
}
