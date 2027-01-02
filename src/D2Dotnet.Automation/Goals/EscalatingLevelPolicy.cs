using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Goals;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's QuestRunner's level wanted (its
// IRequiredLevelPolicy.RequiredLevel, HardTryLevel) and what a flight counts (CountBossBeating, CountHardTry), moved
// verbatim with their state (_beatenByBoss, _hardTries, _hardTriedAt, _bossTriedAt, _lastBeating, _bossLifeSeen). Kept by
// quest as before: an activity says its quest through IQuestActivity (another is keyed by its LogName and has no guide
// level). The levelling's flights go to the AreaDifficultyMemory, as CountHardTry sent them to _tooHardToLevel.
// DateTime.UtcNow is the TimeProvider's. Departure, and why: the state is the policy's own for the run (it was the
// QuestRunner's fields).
// Stage 69 (step 17): the ILegacyLevelling seam is retired: the difficulty is the act map's, them and the monsters the
// reader's.

/// <summary>
/// The level an activity needs now: its own minimum (1 for every quest), past five beatings by an act boss a level more than
/// the character was first beaten at for every second one, and a level more for every third try of any other quest that ended in flight.
/// </summary>
public sealed partial class EscalatingLevelPolicy : IRequiredLevelPolicy, ICountsTries
{
    private readonly IActMap _act;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly ILevellingPlan _plan;
    private readonly ILevellingProgress _levelling;
    private readonly AreaDifficultyMemory _memory;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private (string Name, Difficulty Difficulty)? _loaded;

    /// <summary>A policy reading them through <paramref name="reader"/>, over <paramref name="plan"/>.</summary>
    /// <param name="act">The act's map: the difficulty played.</param>
    /// <param name="reader">Them and the monsters about them as the memory has them (no safe point).</param>
    /// <param name="data">The levels' acts.</param>
    /// <param name="plan">The guide's level before each act boss.</param>
    /// <param name="levelling">Whether the character is levelling, and where.</param>
    /// <param name="memory">The areas too hard to level in.</param>
    /// <param name="time">The time (the system's when null).</param>
    /// <param name="logger">The log lines.</param>
    public EscalatingLevelPolicy(IActMap act, GameReader reader, GameDatabase data, ILevellingPlan plan, ILevellingProgress levelling,
        AreaDifficultyMemory memory, TimeProvider? time = null, ILogger<EscalatingLevelPolicy>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(levelling);
        ArgumentNullException.ThrowIfNull(memory);
        (_act, _reader, _data, _plan, _levelling, _memory) = (act, reader, data, plan, levelling, memory);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What is kept of the mercenary: one missed on a try that drove the character out is brought back for the next (null: not told).</summary>
    public Town.MercenaryState? Mercenary { get; init; }

    /// <summary>The waypoints the character has: one more of them since the last flight begins the count of a quest's tries anew (null: not told).</summary>
    public IWaypointRegistry? Waypoints { get; init; }

    // How many waypoints were theirs when the last flight of a quest was counted.
    // (Four flights on the 430 steps to the River of Flame's waypoint, then it was theirs, 154 steps from the Hellforge: the fifth and sixth from there would have sent
    // Kessra levelling for a way they need not walk again; run4474 00:08-00:16, 30 December 2026.)
    private readonly Dictionary<string, int> _waypointsAt = [];

    private DateTimeOffset Now => _time.GetUtcNow();

    // How often each act boss's quest has ended with the character driven out at low life by the boss: every second time
    // it levels once more before the next try (the guides' levels assume better gear than a bot finds).
    private readonly Dictionary<string, int> _beatenByBoss = [];

    // Any other quest whose tries end in flight (low life or mana, a death): every third one levels them once more first
    // (Izual's Plains of Despair drove them out 28 times at level 30, and no level was gained in hours).
    private Dictionary<string, int> _hardTries = [];
    private Dictionary<string, int> _hardTriedAt = [];
    private readonly Dictionary<(string Name, Difficulty Difficulty), (Dictionary<string, int> Tries, Dictionary<string, int> At)> _hardOf = [];
    private readonly Dictionary<string, int> _bossTriedAt = [];

    // Driven out (low life, or dead) of an act boss's quest with the boss about: every second time, the level to reach
    // before the next try goes up by one, from the level it was first tried at.
    private readonly Dictionary<string, DateTimeOffset> _lastBeating = [];
    private readonly Dictionary<string, int> _bossLifeSeen = [];

    // The key the counts are kept by: the quest and its quest log's line as the game would show it now, read from memory.
    // The game makes that line, when it draws the log, of the quest's flags and of the quest's items the character carries (Khalim's
    // Will's flags read None at the Eye, the Brain and the Heart: its line follows the relics carried); the line itself is
    // kept nowhere in the interface (the quest log panel read whole, 14:59). So the key is those: one count for each line
    // of each quest (the user, 17 December 2026: "tracking tries for each phase of a quest ... based on the current text
    // of the quest in the quest log, read from the memory"). An errand's is its own title. (By the quest alone, Khalim's
    // Eye, Brain, Heart and Flail shared one count: the Eye's five tries sent their levelling before the Brain was tried.)
    private string KeyOf(IActivity activity)
    {
        if (activity is not Quests.QuestActivity { IsErrand: false } quest)
            return $"{QuestRunner.IdOf(activity)}: {activity.Title}";
        var flags = _reader.ReadQuests().GetValueOrDefault(quest.Quest);
        var carried = _reader.ReadInventory().Items.Where(i => i.Location is not ItemLocation.Vendor && quest.ItemsOfQuest.Contains(i.Class))
            .Select(i => i.Class).Distinct().Order();
        // (And the step's title: the Cube and the Staff of Kings are one quest with one line, and each knows its own item only, so the
        // Cube's two trips made the Staff's first its third; run3903 09:24:14, 23 December 2026.)
        // (Khalim's Will was only taken up on entering the Flayer Jungle, no step of it done: the Eye's two flights were forgotten, and the character left the jungle, half
        // cleared and with a portal standing in it, for the Eye and the Spider Forest again; run4573 06:44:15, 31 December 2026.)
        return $"{quest.Quest}, {quest.Title}: {(ushort)(flags & ~TakenUp)}; carrying {string.Join(" ", carried)}";
    }

    // What the game notes as a quest is taken up and gone out for, by itself no step of it done.
    private const QuestStatus TakenUp = QuestStatus.QuestInitiated | QuestStatus.LeaveTown | QuestStatus.EnterFirstArea;

    // The activity's name in the log lines.
    private static string NameOf(IActivity activity) => activity.Title;

    /// <summary>
    /// The tries of a quest that end in flight (driven out, or a death) before any level is asked of them for it: until then
    /// the character tries it at the level the character has. (The user, 17 December 2026: "before determining that leveling is needed, it
    /// should try doing a quest or action more than 5 times"; at level 86 Tainted Sun waited for the guides' 87 untried.)
    /// </summary>
    public const int TriesFirst = 5;

    // The tries of the quest that ended in flight: its boss's beatings and its hard tries.
    private int Failed(string key) => _beatenByBoss.GetValueOrDefault(key) + _hardTries.GetValueOrDefault(key);

    int ICountsTries.DrivenOut(IActivity activity)
    {
        LoadHardTries(_reader.ReadMainPlayer());
        return Failed(KeyOf(activity));
    }

    /// <summary>
    /// Whether <paramref name="activity"/> is still within its first <see cref="TriesFirst"/> tries, tried at the level the character
    /// has whatever is foreseen of it (the user, 17 December 2026: a quest is tried five times before the character levels for it).
    /// </summary>
    public bool StillTrying(IActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        LoadHardTries(_reader.ReadMainPlayer());
        return Failed(KeyOf(activity)) < TriesFirst;
    }

    // The levels the boss's beatings ask past the guide's: one at the sixth, one more every second after it.
    private int BeatingLevels(string key) =>
        _beatenByBoss.GetValueOrDefault(key) is var beaten && beaten > TriesFirst ? (beaten - TriesFirst + 1) / 2 : 0;

    private int BossLevel(IActivity activity) =>
        activity is IQuestActivity { IsErrand: false } quest ? _plan.BossLevel(_act.Act.Difficulty, quest.Quest) : 0;

    /// <inheritdoc/>
    public int RequiredLevel(IActivity activity, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var key = KeyOf(activity);
        LoadHardTries(_reader.ReadMainPlayer());
        // Tried first at the level the character has: only once more than TriesFirst tries failed is any level asked for it.
        if (Failed(key) <= TriesFirst)
            return activity.MinimumLevel(context);
        // An act boss then a level more than the character was first beaten at, every second beating past TriesFirst. No level of the
        // guides' is asked for any quest (the user, 20 December 2026: "Don't make it so that certain quests or certain
        // levels have level requirements"): only their own failures ask for one.
        var guide = activity is IQuestActivity { WaitsForGuideLevel: true } && BossLevel(activity) > 0 && _bossTriedAt.TryGetValue(key, out var triedAt)
            ? triedAt + BeatingLevels(key)
            : 0;
        return Math.Max(Math.Max(activity.MinimumLevel(context), guide), activity is Quests.QuestActivity { TriesLevelCharacter: true } ? 0 : HardTryLevel(key));
    }

    // Driven out (low life or mana, too dangerous, a death): CountBossBeating, as the ladder's catches called it.
    /// <inheritdoc/>
    public void Record(IActivity activity, TryOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(activity);
        // Levelling, the mana goes into what the character kills: a trip for potions says nothing against the area. (Every area of
        // Act 4 and the Durance of Hate came off the list at 58 in half an hour, several at full life with the mana gone.)
        if (outcome == TryOutcome.OutOfMana && _levelling.Levelling)
            return;
        // Tries that level them are what the character would be sent away to do: no sign that the character is too weak. Only a death counts
        // whatever the character gained, as for a levelling area.
        // (Terror's End in Nightmare asked for five levels more after 17 tries: three were deaths, the rest trips to town to
        // heal and games left early, and the character had gained four levels by them.)
        var worthIt = GaveEnough(activity) && outcome != TryOutcome.Died;
        // To town for mana and back through the portal: the character killed, and what is killed stays dead. Only a trip with nothing gained
        // since the one before says that the mana goes nowhere.
        // (Brakka, whose War Cries cost 30 mana each, cleared the River of Flame's first rooms, went for mana and was "driven out 1 times": five such
        // trips sent them levelling, away from a quest that went well; run4150 07:08:28, 26 December 2026.)
        // (Nor a trip to heal and back through the portal, for the same reason: Hell's High Council, four of its members killed over three such trips, was
        // "driven out" of at each; run4228 06:28-06:30, 27 December 2026.)
        if ((outcome is TryOutcome.OutOfMana or TryOutcome.HealedInTown) && KilledSinceTheLastTrip(activity))
        {
            MercenaryMissed(activity);
            TakeOneBack(KeyOf(activity));
            Log(_logger, $"{NameOf(activity)}: to town {(outcome == TryOutcome.OutOfMana ? "for mana" : "to heal")}, and what was killed stays dead: not counted as too hard.");
            return;
        }

        CountBossBeating(activity, outcome == TryOutcome.Died, worthIt);
    }

    // A trip that went well takes one hard try back: only more tries lost than won ask for a level.
    // (Five runs at the frozen Anya lost, then fought through, 27 killed of 66 met in five minutes over seven trips home, and at the one trip of ten seconds with none
    // killed "driven out 6 times; levelling to 77 first"; run4607 17:52:46-17:58:26, 31 December 2026.)
    private void TakeOneBack(string key)
    {
        LoadHardTries(_reader.ReadMainPlayer());
        if (!_hardTries.TryGetValue(key, out var tries))
            return;
        if (tries > 1)
        {
            _hardTries[key] = tries - 1;
            return;
        }

        _hardTries.Remove(key);
        _hardTriedAt.Remove(key);
    }

    // Them as the character was at the last trip for mana or to heal out of each activity.
    private readonly Dictionary<string, MainPlayer> _lastTrip = [];

    // Whether the character gained any experience since the last such trip out of it (the first trip: taken as true). Not with an act boss
    // about: their life says it better, and is kept for the next flight (CountBossBeating).
    private bool KilledSinceTheLastTrip(IActivity activity)
    {
        var key = KeyOf(activity);
        if (_reader.ReadMainPlayer() is not { } now)
            return false;
        var killed = !_lastTrip.TryGetValue(key, out var from)
            || Activities.LevellingActivity.GainOf(from, now, _data.ExperienceOfLevel).Experience > 0;
        _lastTrip[key] = now;
        return killed && (BossLevel(activity) == 0 || ActBossNear(now) is null);
    }

    // A mercenary who died on this try is brought back for the next. Each quest's tries for itself, and no errand's or levelling's.
    // (Trips out of the Frozen River, won without them, counted for Nihlathak's Temple, tried once, and one out of the Jail where gold was farmed for them: 94,140
    // gold was farmed for a way lost once; run4666 10:58:50 and 11:04:19, 2 January 2027.)
    private void MercenaryMissed(IActivity activity)
    {
        if (Mercenary is { MercenaryDead: true } alone && activity is IQuestActivity { IsErrand: false } quest)
            alone.Missed(quest.Quest);
    }

    private Monster? ActBossNear(MainPlayer player) => _reader.ReadMonsters()
        .FirstOrDefault(m => DefaultSurvivalPolicy.ActBosses.Contains(m.Class) && player.Position.DistanceTo(m.Position) <= 40);

    // Them as the character was when the tries of each activity last gave enough (at first: at the end of its first try).
    private readonly Dictionary<string, MainPlayer> _gainsFrom = [];

    // Whether the tries of it gave a twentieth of a level since they last did (several short ones add up).
    private bool GaveEnough(IActivity activity)
    {
        var key = KeyOf(activity);
        if (_reader.ReadMainPlayer() is not { } now)
            return false;
        var enough = _gainsFrom.TryGetValue(key, out var from)
            && Activities.LevellingActivity.GainOf(from, now, _data.ExperienceOfLevel).LevelShare >= AreaDifficultyMemory.WorthAFlight;
        if (enough || from is null)
            _gainsFrom[key] = now;
        return enough;
    }

    // The level the hard tries ask for (0 when none).
    private int HardTryLevel(string key)
    {
        LoadHardTries(_reader.ReadMainPlayer());
        // (A level more for every third flight past TriesFirst: the sixth asks for one, the ninth for two.)
        var tries = _hardTries.GetValueOrDefault(key);
        return tries > TriesFirst ? _hardTriedAt[key] + (tries - TriesFirst + 2) / 3 : 0;
    }

    // The hard tries of who plays, on this difficulty.
    private void LoadHardTries(MainPlayer? me)
    {
        if (me is not { Name.Length: > 0 } || _loaded == (me.Name, _act.Act.Difficulty))
            return;
        _loaded = (me.Name, _act.Act.Difficulty);
        if (!_hardOf.TryGetValue((me.Name, _act.Act.Difficulty), out var own))
            _hardOf[(me.Name, _act.Act.Difficulty)] = own = ([], []);
        (_hardTries, _hardTriedAt) = own;
    }

    private void CountHardTry(IActivity quest, bool died, bool worthIt)
    {
        // Driven out while levelling: that area is too hard for now (the Chaos Sanctuary, the hardest of Act 4's, drove
        // them out at once); the next easier one is levelled in until the character gains a level.
        // (The area the character was going to level in, not the one the character stood in: the River of Flame on the way to the Chaos
        // Sanctuary.)
        if (_levelling.Levelling && _reader.ReadMainPlayer() is { } leveller && !leveller.Area.IsTown())
        {
            // (Only when the character stands in that area's act: in the Flayer Jungle on another errand, a levelling area left
            // behind in Act 2 was blamed, and the Dry Hills, the Far Oasis, the Halls of the Dead and the Palace Cellar
            // went off the list at level 36, until the character levelled in the Catacombs for next to nothing.)
            var area = _levelling.LevellingIn is { } levellingIn && _data.Levels.Find(levellingIn)?.Act == _data.Levels.Find(leveller.Area)?.Act
                ? levellingIn
                : leveller.Area;
            switch (_memory.DrivenOut(area, leveller.Level, died))
            {
                case DrivenOutCount.FirstTime:
                    Log(_logger, $"Driven out (in {leveller.Area}) while levelling in {area}, the first time at level {leveller.Level}.");
                    return;
                case DrivenOutCount.Judged:
                    Log(_logger, $"Driven out (in {leveller.Area}) while levelling in {area}: still safe enough by what its monsters can do, and what it gives decides.");
                    return;
                case DrivenOutCount.WorthIt:
                    Log(_logger, $"Driven out (in {leveller.Area}) while levelling in {area}: it gave enough all the same, not counted.");
                    return;
                case DrivenOutCount.TooHard:
                    Log(_logger, $"Driven out (in {leveller.Area}) while levelling in {area}: an easier area until level {leveller.Level + 1}.");
                    return;
                default:
                    return;
            }
        }

        // (Gold farming's trips to town to heal are its way of working without potions, not a sign the character is too weak.)
        var key = KeyOf(quest);
        if (_levelling.Levelling || quest is IFundsActivity || _reader.ReadMainPlayer() is not { } player
            || (_lastBeating.TryGetValue(key, out var last) && Now - last < TimeSpan.FromSeconds(60)))
            return;
        LoadHardTries(player);
        if (worthIt || quest is Quests.QuestActivity { TriesLevelCharacter: true })
        {
            Log(_logger, $"{NameOf(quest)}: driven out, but the tries level them: not counted as too hard.");
            return;
        }

        _lastBeating[key] = Now;
        MercenaryMissed(quest);
        var waypoints = Waypoints?.Known(player).Count ?? 0;
        if (_waypointsAt.TryGetValue(key, out var had) && waypoints > had && _hardTries.Remove(key))
        {
            _hardTriedAt.Remove(key);
            Log(_logger, $"{NameOf(quest)}: a waypoint more is theirs since the last flight, so the tries are counted anew.");
        }
        _waypointsAt[key] = waypoints;
        _hardTriedAt.TryAdd(key, player.Level);
        var tries = _hardTries[key] = _hardTries.GetValueOrDefault(key) + 1;
        Log(_logger, tries > TriesFirst
            ? $"{NameOf(quest)}: driven out {tries} times; levelling to {HardTryLevel(key)} first."
            : $"{NameOf(quest)}: driven out {tries} times; tried again as the character is, up to {TriesFirst} times.");
    }

    private void CountBossBeating(IActivity quest, bool died, bool worthIt)
    {
        if (BossLevel(quest) == 0)
        {
            CountHardTry(quest, died, worthIt);
            return;
        }

        var key = KeyOf(quest);
        var player = _reader.ReadMainPlayer();
        if (player is null || ActBossNear(player) is not { } boss)
        {
            // Driven out on the way to the boss (the Chaos Sanctuary's packs before Diablo: 60 tries in 2.5 hours at
            // level 34, never a beating counted, so never levelled): a hard try, like any other quest's.
            if (player is not null)
                CountHardTry(quest, died, worthIt);
            return;
        }
        // Worn down since the last flight (back through their portal, the boss as hurt as the character left them): progress, not a
        // beating; the levelling waits while each round takes some of their life.
        var bossLife = boss.LifePercent ?? 100;
        var before = _bossLifeSeen.GetValueOrDefault(key, 100);
        // (More life than it was left with: another game's boss, whole again. Duriel at 74 % when the game was left, brought from 100 to 87 % in the
        // next one, and it was "beaten by the boss 3 times"; run3954 21:36:14, 23 December 2026.)
        if (bossLife > before + 5)
            before = 100;
        _bossLifeSeen[key] = bossLife;
        if (bossLife < before - 2)
        {
            Log(_logger, $"{NameOf(quest)}: {boss.Class} is down to {bossLife}% (from {before}%): not counted as a beating.");
            return;
        }

        // One fight is one beating: the flee to town and the leaving of the game after it (seconds apart) count once.
        if (_lastBeating.TryGetValue(key, out var last) && Now - last < TimeSpan.FromSeconds(60))
            return;
        _lastBeating[key] = Now;
        _bossTriedAt.TryAdd(key, player.Level);
        var beaten = _beatenByBoss[key] = _beatenByBoss.GetValueOrDefault(key) + 1;
        Log(_logger, $"{NameOf(quest)}: beaten by the boss {beaten} times{(beaten > TriesFirst ? $"; levelling to {_bossTriedAt[key] + BeatingLevels(key)} first" : $"; tried again as the character is, up to {TriesFirst} times")}.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
