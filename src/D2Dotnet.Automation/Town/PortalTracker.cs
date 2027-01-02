using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Town;

// Stage 27 of the architecture's migration (.claude/rules/state-lifetimes.md): the SampleBot's Bot._portalArea and ForgetPortal, and the lifecycle
// handler ForgetPortalOnNewGame of stage 26's behaviour commit (order 0: forgotten before leaving and after entering, on
// every new-game path), in one place. Game-scoped: a portal never outlives its game.

/// <summary>
/// The area of the town portal the character came home by, left standing in town as a way back there; forgotten with every new
/// game (a portal belongs to the game it was cast in).
/// </summary>
public sealed class PortalTracker : IGameLifecycleHandler
{
    /// <summary>The area the last town portal was opened in, or null when none stands to go back through.</summary>
    public AreaId? Area { get; private set; }

    /// <summary>Where in town the character came out of it: it stands there; null when not known.</summary>
    public Point? CameOutAt { get; private set; }

    /// <summary>How many monsters stood round the portal as the character last went home by one.</summary>
    public int StoodRound { get; set; }

    /// <summary>Remembers the portal the character just came home by, from <paramref name="area"/>.</summary>
    /// <param name="area">The level it leads back to.</param>
    /// <param name="cameOutAt">Where in town the character came out of it, when known.</param>
    public void Remember(AreaId area, Point? cameOutAt = null)
    {
        Entered(area);
        (Area, CameOutAt, QuestWaits, _overTheGround) = (area, cameOutAt, false, null);
    }

    /// <summary>Notes that the character is in <paramref name="area"/>, whichever way they came: a quest left there waits no more (<see cref="QuestLeftIn"/>).</summary>
    /// <param name="area">The level.</param>
    public void Entered(AreaId area)
    {
        QuestLeftIn = QuestLeftIn == area ? null : QuestLeftIn;
        // (From one level to another, not by way of town: the one before lies behind the character.)
        if (_in is { } last && last != area && !last.IsTown() && !area.IsTown())
            _gotThrough[last] = (RunsNow(last), Lost: false);
        _in = area;
    }

    // Whether the character goes through (area) at a run this time: run past in this game, and not fought through since.
    // (Driven home from two runs through the Crystalline Passage, then through it fighting with some sixty killed, which counted as a run for those two: at a run again at each of the next
    // four entries, dead on one and out of the game on two; run4663 10:02:20-10:14:56, 2 January 2027.)
    private bool RunsNow(AreaId area) => _ranPast.Contains(area) && !IsFoughtThrough(area);

    private AreaId? _in;

    /// <summary>The level the character is in, as last entered in this game; null before the first.</summary>
    internal AreaId? In => _in;

    // How the character got through a level the last time, at a run or fighting, and whether they were driven out the same way since: done again until it fails twice in a row.
    // (Of the levels gone through in 130 games in Hell: fought through the last time, a fight got through again 221 of 262 times and a run 22 of 31; run through the last time, a run 46 of
    // 69 and a fight 21 of 43. The Ancients' Way was fought through twice, and then run at five times by turns, out of the game each time; run4531 18:07:21-18:20:23, 30 December 2026.)
    private readonly Dictionary<AreaId, (bool Ran, bool Lost)> _gotThrough = [];

    /// <summary>
    /// True while the portal, or the way over the ground where a pack stands round it, leads back to a quest broken off for town (potions, healing, room): what was
    /// killed on its way is dead in this game alone.
    /// </summary>
    public bool QuestWaits { get; private set; }

    /// <summary>Notes that a quest was broken off for the trip through the portal that stands, if one does.</summary>
    // (Not one whose fight begins anew: nothing waits at the Ancients' altar.)
    public void BrokenOff()
    {
        QuestWaits = (Area ?? _overTheGround) is { } there && !there.BeginsAnew();
        QuestLeftIn = QuestWaits ? Area ?? _overTheGround : null;
    }

    /// <summary>
    /// The level a quest was broken off in for town in this game, also once another portal was taken since (home from a hunt for gold): null once the character is there again. What was killed there is dead in this game alone.
    /// </summary>
    // (Half of the Chaos Sanctuary cleared in 16 minutes, home for mana without the gold for it, 101,585 gold from the Jail in the same game, and by its portal home the quest was
    // forgotten: off to the Countess, a new game after it; run4494 05:06:16-05:12:09, 30 December 2026.)
    public AreaId? QuestLeftIn { get; private set; }

    private AreaId? _overTheGround;

    /// <summary>Forgets the portal to <paramref name="area"/> for the way over the ground: a quest broken off there waits all the same, until the character is out of town again.</summary>
    /// <param name="area">The level.</param>
    // (Twenty-odd killed on the way to Diablo, the portal given up for five standing round it, and off to the Countess in Act 1, a new game after it: all of them to kill
    // again; run4395 01:22:50-01:22:55, 29 December 2026.)
    // (A run that ends so is lost as one that ends out of the game: nothing was killed on it, and the next begins at the waypoint again. Five runs into the Worldstone Keep's second level
    // in six minutes, home from four of them with 5 to 24 round the portal, and the level never fought through; run4554 00:17:04-00:22:59, 31 December 2026. After one such way home a run
    // came through 19 of 44 times and a fight 9 of 29; after two or more, a run 3 of 16. What a fight killed stays dead: home from one is not counted.)
    internal void ByTheGround(AreaId area)
    {
        if (_ranPast.Contains(area) && IsRunThrough(area))
            Lost(area);
        Forget();
        _overTheGround = area;
    }

    /// <summary>
    /// Where in the field their last portal was opened (a new one closes it): known after the game drops it from its objects,
    /// as it does with the rooms far behind them (run2781: "out of sight" a hop or two later). Null when none this game.
    /// </summary>
    public (AreaId Area, Point At)? Opened { get; private set; }

    /// <summary>Remembers where the character just opened a portal in the field.</summary>
    /// <param name="area">The level.</param>
    /// <param name="at">Where it stands.</param>
    // (One opened well away from the last is another portal: no boss has waited at it yet. Two arrivals by an archer's pack, then the pack fought and a new portal opened 25 steps
    // on, with none near: refused for those two, and the Tower walked anew from the waypoint; run4395 01:11:19, 29 December 2026.)
    public void Open(AreaId area, Point at)
    {
        if (BesideBoss is not null && Opened is { } last && (last.Area != area || last.At.DistanceTo(at) > SamePlace))
            BesideBoss = null;
        Opened = (area, at);
    }

    // As far as a boss is counted as waiting at a portal (TownPortalService.ClearToOpen): one opened nearer than this stands where the last one stood.
    private const int SamePlace = 15;

    /// <summary>
    /// The level a boss not yet dead is fought in with a town portal standing for it, whichever level that is: fought hit and run from there on, as an act boss's
    /// (<see cref="Survival.Retreat.IsHitAndRun"/>). Null when none is.
    /// </summary>
    public AreaId? BossLevel { get; private set; }

    /// <summary>Notes that a town portal stands for the fight with a boss in <paramref name="area"/>, or, with null, that the boss is dead.</summary>
    /// <param name="area">The level, or null.</param>
    // (Radament alone at 77 %, some fifty of the undead round them killed in 3.5 minutes, and one blow of 40 %: out of the game, and all of them back; run4327
    // 08:24:20, 28 December 2026. Beside Andariel the same blow was a walk through the portal.)
    public void StandsForABoss(AreaId? area) => BossLevel = area;

    // (Kept from game to game: the monsters that drove the character out are there anew in the next.)
    private readonly HashSet<AreaId> _drivenOutOf = [];

    // Those of them run through the next time: not one where it was a run they were driven out of.
    private readonly HashSet<AreaId> _runThrough = [];

    // Those a run was driven out of once since the last fight through them.
    private readonly HashSet<AreaId> _ranOnce = [];

    /// <summary>
    /// Whether the character had to leave the game for their life in <paramref name="area"/> since the bot started: fought hit and run from then on, their portal brought
    /// along (<see cref="TownPortalService.BringPortalAlongAsync"/>), so that the next flight is a walk through it and what was killed stays dead. So too in one behind
    /// a boss whom a new game brings back (<see cref="BehindABoss"/>).
    /// </summary>
    /// <param name="area">The level.</param>
    public bool WasDrivenOutOf(AreaId area) => _drivenOutOf.Contains(area);

    /// <summary>
    /// Whether one who only passes through <paramref name="area"/>, to a way out of it or its waypoint, runs past what stands in it: a level behind a boss whom a new game brings
    /// back (<see cref="BehindABoss"/>), any that they come to after running past what stood in another this game, and any the character had to leave the game in for their life while they fought through it. Driven out of two runs as well, they fight
    /// through it the next time, and then run again. However they got through it the last time, at a run or fighting, they do again, until driven out twice in a row that way.
    /// </summary>
    /// <param name="area">The level.</param>
    // (With the waypoint of the Durance's second level theirs, no boss lay before it any more, and the character fought on through it: out of the game four times in four minutes,
    // each on Undead Stygian Dolls blown up beside them; run through the visit before, two minutes in it cost nothing; run4370 19:02:24-19:04:30, run4371 19:06:10-19:10:07,
    // 28 December 2026.)
    // (By turns: of some fifty runs in Hell five got through. The Arreat Plateau run through twice and out of the game each time, most of its packs behind the character by then,
    // where the first game had fought its way to the Crystalline Passage; run4405 05:21-05:32, 29 December 2026.)
    // (Two runs to a fight: through the River of Flame 11 of 52 runs came to the Chaos Sanctuary and 6 of 113 fights, a try over in half a minute either way, and of 37 arrivals 35 were at a
    // run, most of them followed by two to six minutes of fighting there; run4483 to run4511, 30 December 2026.)
    // (Not yet driven out of it, but come to by running past what stood in one before it: on at the run. Across the Outer Steppes and the Plains of Despair in a minute, then a stand at the
    // entrance of the City of the Damned, 27 s among Venom Lords and Stranglers, and home at 48 % life with its waypoint 200 steps off; run4471 23:33:15-23:33:42, 29 December 2026.)
    public bool IsRunThrough(AreaId area) => IsBehindABoss(area) || (_gotThrough.TryGetValue(area, out var way) ? way.Ran : _drivenOutOf.Contains(area) ? _runThrough.Contains(area) : _ranPast.Count > 0 && !area.IsTown());

    /// <summary>Whether <paramref name="area"/> is fought through this time, the character having been driven out of two runs in a row there: also on the way to what is reached once and kept.</summary>
    /// <param name="area">The level.</param>
    // (Eleven runs at the frozen Anya in an hour, each out of the game among Dark Lancers and Ghosts but for one that came to the last bend, while the Crystalline Passage before it was
    // fought through from portal to portal with 25 killed and no game left; run4520 15:26 to run4524 16:37, 30 December 2026.)
    public bool IsFoughtThrough(AreaId area) =>
        !IsBehindABoss(area) && (_gotThrough.TryGetValue(area, out var way) ? !way.Ran : _drivenOutOf.Contains(area) && !_runThrough.Contains(area));

    private readonly HashSet<AreaId> _drivenFromARun = [];

    /// <summary>Whether the character had to leave the game on a run in <paramref name="area"/>: the next run there keeps on what protects them, and is no faster for it.</summary>
    /// <param name="area">The level.</param>
    // (Burst of Speed in Fade's place costs nothing by and large: 0.14 games left a minute in 213 runs with it, 0.13 in 139 without, at one and a half times the pace. But 1.29 a minute in the
    // Frozen River, whose Gloams shoot lightning for 700 life at once at 58 % resistance, 75 % with Fade; run4440 to run4525, 30 December 2026.)
    public bool WasDrivenFromARunIn(AreaId area) => _drivenFromARun.Contains(area);

    // (Emptied with each game: in the next, all of them are alive again whichever way was taken.)
    private readonly HashSet<AreaId> _ranPast = [];

    /// <summary>Notes that the character runs past what stands in <paramref name="area"/> without a fight (<see cref="Navigation.RunPast"/>).</summary>
    /// <param name="area">The level.</param>
    public void RunsPast(AreaId area) => _ranPast.Add(area);

    /// <summary>Whether the character ran past what stands in <paramref name="area"/> this game: the way over the ground to where they were is among all of them again.</summary>
    /// <param name="area">The level.</param>
    // (Six round the portal halfway to the Great Marsh's waypoint, and the way "over the ground" taken instead: the Spider Forest and half the marsh anew, all run past before, and out of the
    // game in the first of them a minute later; run4441 16:23:28-16:24:33, 29 December 2026.)
    public bool WasRunPast(AreaId area) => _ranPast.Contains(area);

    /// <summary>Whether the character's portal is brought along in every level from the first visit on: one who walks, in Hell; null: only where they were driven out.</summary>
    // (Driven out of the Outer Steppes and twice of the Jail on the first visit since the bot started, "no portal of theirs in sight" each time, eleven killed for nothing in the first; run4376 20:19:27,
    // run4377 20:35:43, run4378 20:37:08, 28 December 2026. Where they had been driven out before, the same blows were a walk through it, twice in a row; run4377 20:31:02, 20:33:21.)
    public Func<bool>? FromTheFirstVisit { get; init; }

    /// <summary>
    /// Whether the character's town portal is brought along in <paramref name="area"/>, which is fought hit and run then: where they were driven out before (<see cref="WasDrivenOutOf"/>), or in
    /// every level (<see cref="FromTheFirstVisit"/>). Never on Arreat Summit, where a portal turns the Ancients to stone again.
    /// </summary>
    /// <param name="area">The level.</param>
    public bool ComesAlong(AreaId area) => !Survival.RetreatOptions.PortalUndoesFight(area) && (WasDrivenOutOf(area) || !area.IsTown() && FromTheFirstVisit?.Invoke() == true);

    /// <summary>Whether there is a level the character's portal is brought along in (<see cref="ComesAlong"/>).</summary>
    public bool BroughtAlong => _drivenOutOf.Count > 0 || FromTheFirstVisit?.Invoke() == true;

    /// <summary>Notes that the character left the game for their life in <paramref name="area"/>.</summary>
    /// <param name="area">The level.</param>
    // (Palace Cellar level 2 in Hell, two unique packs of archers and mages: out of the game six times in ten minutes, at 42 to 58 %, with some of them killed each
    // time and all of them back; run4331 09:43:47 to run4332 09:51:06, 28 December 2026.)
    public void DrivenOutOf(AreaId area)
    {
        if (area.IsTown())
            return;
        if (RunsNow(area))
            _drivenFromARun.Add(area);
        Lost(area);
    }

    // The way through it failed, as it was gone: the same way once more, then the other.
    private void Lost(AreaId area)
    {
        var ran = IsRunThrough(area);
        _drivenOutOf.Add(area);
        if (_gotThrough.TryGetValue(area, out var way) && way.Ran == ran)
        {
            if (!way.Lost)
            {
                _gotThrough[area] = way with { Lost = true };
                return;
            }

            _gotThrough.Remove(area);
        }

        if (ran && !_ranOnce.Add(area))
        {
            _ranOnce.Remove(area);
            _runThrough.Remove(area);
        }
        else
            _runThrough.Add(area);
    }

    /// <summary>
    /// Notes that the way to <paramref name="area"/> leads past a boss whom a new game brings back: their portal comes along there from the first visit on, not
    /// only once the character had to leave the game in it, and one who walks runs through it past the monsters.
    /// </summary>
    /// <param name="area">The level.</param>
    // (The High Council killed in eight minutes, and out of the game at 46 % life in the Durance's first level with no portal in sight: all of them to fight
    // again; run4358 16:10:39-16:18:38, 28 December 2026.)
    public void BehindABoss(AreaId area)
    {
        _drivenOutOf.Add(area);
        _behindABoss.Add(area);
    }

    private readonly HashSet<AreaId> _behindABoss = [];

    /// <summary>Whether the way over the ground to <paramref name="area"/> leads past a boss whom a new game brings back (<see cref="BehindABoss"/>): the way back is the portal alone, whoever stands round it.</summary>
    /// <param name="area">The level.</param>
    public bool IsBehindABoss(AreaId area) => _behindABoss.Contains(area);

    /// <summary>Forgets the way back through the town portal (taken, or it leads somewhere too dangerous).</summary>
    public void Forget() => (Area, CameOutAt, QuestWaits, _overTheGround) = (null, null, false, null);

    /// <summary>
    /// The boss the character came out of their town portal beside, in which area and how many times in a row; null when the last
    /// arrival through one was clear of bosses. Times counts only the arrivals since which the boss has lost no life.
    /// </summary>
    public (AreaId Area, MonsterId Boss, int Times)? BesideBoss { get; private set; }

    private int _bossLife;

    /// <summary>
    /// Notes an arrival through their town portal in <paramref name="area"/>: beside <paramref name="boss"/>, or clear of bosses
    /// (null). Once the boss has lost life since the last such arrival, that one was fought from, and the count begins anew.
    /// </summary>
    /// <param name="area">The level.</param>
    /// <param name="boss">The boss the character came out beside.</param>
    /// <param name="life">The boss's life, in percent.</param>
    // (Duriel, who runs faster than the character, stands at the portal each time and is hurt each time all the same: 78 % and then 69 % at the
    // arrivals of run3908 10:30:36 and 10:31:28, 23 December 2026. On foot the character comes in at the same place, a minute later.)
    public void CameOut(AreaId area, MonsterId? boss, int life = 100)
    {
        BesideBoss = boss is not { } b ? null
            : BesideBoss is { } last && last.Area == area && last.Boss == b && life >= _bossLife ? (area, b, last.Times + 1) : (area, b, 1);
        _bossLife = life;
    }

    /// <summary>
    /// True when their town portal to <paramref name="area"/> has opened beside the same boss at least twice in a row and the boss lost no life between: they
    /// wait at it, and a way back on foot meets them where they have not waited.
    /// </summary>
    public bool BossWaitsAt(AreaId area) => BesideBoss is { Times: >= 2 } b && b.Area == area;

    /// <summary>The way on foot is taken instead of the portal the boss waits at: the next portal is another, opened elsewhere, and counts from none.</summary>
    // (Andariel had stood at two arrivals; the character walked in, opened a portal by the door for a pair of gloves, and it was refused for those two, as was the
    // next: 37 s and 55 s on foot; run4325 07:57:49 and 07:59:40, 28 December 2026.)
    internal void WalksInstead()
    {
        Forget();
        BesideBoss = null;
    }

    /// <inheritdoc />
    /// <remarks>First of all (0): before the skill keys (100) and the corpse (200).</remarks>
    public int Order => 0;

    /// <inheritdoc />
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        _ranPast.Clear();
        _in = null;
        Forget();
        (Opened, BesideBoss, BossLevel, QuestLeftIn) = (null, null, null, null);
        return default;
    }

    /// <inheritdoc />
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        _ranPast.Clear();
        Forget();
        (Opened, BesideBoss, BossLevel, QuestLeftIn) = (null, null, null, null);
        return default;
    }
}
