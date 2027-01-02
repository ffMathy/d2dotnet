using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// Which resistance is worth how much where the character is: by what the act's monsters take of them a second without it and with it, as
/// the threat assessment has them (<see cref="IThreatAssessment.AssessArea"/>).
/// </summary>
/// <remarks>
/// In points of life, as <see cref="DefenseNeeds"/> has it for defence: gear that spares them a tenth of what the act does to them is worth a
/// tenth of their life, whether it does so by defence or by a resistance. Weighed on the last half of the way to the cap, where gear is
/// chosen. Never less than the usual worth, half of it for each resistance and half shared out by what each spares them, as other acts
/// come after this. It is the same whatever the character wears (their life without gear, and each resistance half way to the cap), and all
/// through an act, so that no two sets of gear each look better while the other is worn.
/// </remarks>
public sealed class ResistNeeds
{
    // Between these two on their screen a resistance is tried: the last half of the way to the cap, and more than one good piece gives.
    private const int From = 25, Tried = GearValue.ResistCap - From;

    // Levels after which it is asked again: their level moves the chance to be hit, and that little.
    private const int LevelsAlike = 10;

    private readonly GameDatabase _data;
    private readonly IThreatAssessment _threats;
    private readonly IActMap _acts;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private Known? _known;
    private Act? _asked;

    // The hardest difficulty the character has been in: an easier one is only visited.
    private Difficulty _hardest;

    /// <summary>The resistances' worth by <paramref name="threats"/>.</summary>
    /// <param name="data">The areas of each act.</param>
    /// <param name="threats">What their monsters do to them.</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="logger">The log line.</param>
    public ResistNeeds(GameDatabase data, IThreatAssessment threats, IActMap acts, ILogger<ResistNeeds>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(acts);
        (_data, _threats, _acts) = (data, threats, acts);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Where it is worked out: beside their play (a whole act's packs are weighed, five times over), unless told otherwise.</summary>
    public TaskScheduler Scheduler { get; init; } = TaskScheduler.Default;

    /// <summary>
    /// What a point of each resistance is worth to them in the act the character is in; the usual where that is not known, and while it is
    /// still worked out what it was before.
    /// </summary>
    public ResistWorth For(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_acts.KnownAct?.Difficulty is not { } difficulty || _data.Levels.Find(player.Area) is not { } here)
            return ResistWorth.Usual;
        if (OnlyVisited(difficulty))
            return Volatile.Read(ref _known) is { } before && before.For.Class == player.Class ? before.Worth : ResistWorth.Usual;
        var key = new Act(here.Act, difficulty, player.Class, player.Level / LevelsAlike);
        if (Volatile.Read(ref _known) is { } known && known.For == key)
            return known.Worth;
        lock (_lock)
        {
            if (_asked != key)
            {
                _asked = key;
                _ = Task.Factory.StartNew(() => Find(key, player), CancellationToken.None, TaskCreationOptions.None, Scheduler);
            }
        }

        return Volatile.Read(ref _known) is { } now && now.For.Class == player.Class ? now.Worth : ResistWorth.Usual;
    }

    /// <summary>
    /// False while what the act does to them is still worked out (begun by this, if by nothing before): what gear is best may be another once it is
    /// known.
    /// </summary>
    /// <param name="player">Them.</param>
    public bool IsKnownFor(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _ = For(player);
        return _acts.KnownAct?.Difficulty is not { } difficulty || OnlyVisited(difficulty) || _data.Levels.Find(player.Area) is not { } here
            || (Volatile.Read(ref _known) is { } known && known.For == new Act(here.Act, difficulty, player.Class, player.Level / LevelsAlike));
    }

    // Whether this is an easier difficulty than the character plays: what they go back to is what their gear is for.
    private bool OnlyVisited(Difficulty difficulty)
    {
        if (difficulty > _hardest)
            _hardest = difficulty;
        return difficulty < _hardest;
    }

    private void Find(Act key, MainPlayer player)
    {
        var worth = ResistWorth.Usual;
        try
        {
            worth = Work(player, key.Id, key.Difficulty);
        }
        catch (ObjectDisposedException)
        {
            // The run is over: the work, begun beside the flow just before the bot's end, found the game's provider gone
            // ("Cannot access a disposed object", at every exit once the goal was met, run3719-3721, 20 December 2026).
            return;
        }
        catch (Exception e) when (e is not AutomationInterruptedException)
        {
            _logger.LogError(e, "What this act's monsters do to them could not be worked out: their resistances count as usual.");
        }

        // (The character may have gone on to another act meanwhile: that one's answer is the one waited for.)
        lock (_lock)
        {
            if (_asked == key)
                Volatile.Write(ref _known, new Known(key, worth));
        }
    }

    private sealed record Act(ActId Id, Difficulty Difficulty, CharacterClass Class, int Level);

    private sealed record Known(Act For, ResistWorth Worth);

    private ResistWorth Work(MainPlayer player, ActId act, Difficulty difficulty)
    {
        var areas = _data.Levels.Where(l => l.Act == act && l.MonsterLevelIn(difficulty) > 0 && !KeyedAreas.Holds(l.Id)).Select(l => l.Id).ToList();
        // (Every kind of an area counts, not its worst pack alone: that one is a fire or a poison in most of Act 5, and the lightning of the Black Souls in the Worldstone Keep
        // was seen nowhere. A point of it counted 0.65 against 2.17 of fire, and 110 of it were given up for faster casts; run4685 14:52:44 and run4687 15:16:21, 2 January 2027.)
        double Taken(StatId? with) => areas.Select(a => _threats.AssessArea(With(player, difficulty, with), a))
            .Sum(t => (t.Kinds.Count == 0 ? 0 : t.Kinds.Average(Landing)) + Landing(t.Encounter));
        var without = Taken(null);
        double Spared(StatId stat) => Math.Max(0, without - Taken(stat));
        var (fire, cold, lightning, poison) = (Spared(StatId.FireResist), Spared(StatId.ColdResist), Spared(StatId.LightningResist), Spared(StatId.PoisonResist));
        var usual = ResistWorth.Usual;
        var all = fire + cold + lightning + poison;
        if (all <= 0)
            return usual;
        // (Only shared out, twenty of fire counted for 54 life among Venom Lords whose fire was half of what hit Kessra, 45 % resisted: a belt with them lay in the stash under
        // one with 58 life more, and the fire drove them out of the City of the Damned twice in a minute; run4467 22:40:38 and 22:41:37, 29 December 2026.)
        var life = player.BaseStats.GetValue(StatId.MaxLife) is { } own and > 0 ? own : SkillWorth.UsualLife;
        double Shared(double before, double spared) => Math.Round(Math.Max(before / 2 + usual.Sum / 2 * spared / all, life * spared / without / Tried), 2);
        var worth = new ResistWorth(Shared(usual.Fire, fire), Shared(usual.Cold, cold), Shared(usual.Lightning, lightning), Shared(usual.Poison, poison));
        _logger.LogInformation("Resistances by what this act's monsters do to them: fire {Fire}, cold {Cold}, lightning {Lightning}, poison {Poison} a point.",
            worth.Fire, worth.Cold, worth.Lightning, worth.Poison);
        return worth;
    }

    // What of a forecast reaches them, beside what its fire and lightning do: swings and arrows a fifth. (Of 6,285 packs measured in runs 4500 to 4690, 2 January 2027, those
    // said to do mostly physical damage did 7 % of it, those of fire and of lightning 31 %: who bites is hammered, held or outrun on the way, a bolt is not. Counted in full they
    // hid the elements: two Black Souls did 72 % of what was said, and lightning resistance was given up for faster casts.)
    private const double SwingsThatLand = 0.2;

    private static double Landing(ThreatReport report) =>
        report.LifePerSecond - ((1 - SwingsThatLand) * (report.Parts?.PerSecond.GetValueOrDefault("Physical") ?? 0));

    // Them with each of the four half way to the cap on their screen, and the one tried at it.
    private static MainPlayer With(MainPlayer character, Difficulty difficulty, StatId? tried)
    {
        StatId[] four = [StatId.FireResist, StatId.ColdResist, StatId.LightningResist, StatId.PoisonResist];
        return character with
        {
            Stats = new StatList([.. character.Stats.Where(s => !four.Contains(s.Id)), .. four.Select(s => new Stat(s, GearValue.ResistPenalty(difficulty) + From + (s == tried ? Tried : 0)))]),
        };
    }
}
