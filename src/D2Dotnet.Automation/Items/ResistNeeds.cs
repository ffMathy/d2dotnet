using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// Which resistance is worth how much where she is: by what the act's monsters take of her a second without it and with it, as
/// the threat assessment has them (<see cref="IThreatAssessment.AssessArea"/>).
/// </summary>
/// <remarks>
/// Half of each weight stays the usual one, as other acts come after this; the other half is shared out by what each
/// resistance spares her. All four together are worth what they were. It is the same whatever she wears (asked of her without any
/// resistance), and all through an act, so that no two sets of gear each look better while the other is worn.
/// </remarks>
public sealed class ResistNeeds
{
    // How much of a resistance is tried: half the way to the cap, and more than one good piece gives.
    private const int Tried = 50;

    // Levels after which it is asked again: her level moves the chance to be hit, and that little.
    private const int LevelsAlike = 10;

    private readonly GameDatabase _data;
    private readonly IThreatAssessment _threats;
    private readonly IActMap _acts;
    private readonly ILogger _logger;
    private ((ActId Act, Difficulty Difficulty, CharacterClass Class, int Level) For, ResistWorth Worth)? _known;

    /// <summary>The resistances' worth by <paramref name="threats"/>.</summary>
    /// <param name="data">The areas of each act.</param>
    /// <param name="threats">What their monsters do to her.</param>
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

    /// <summary>What a point of each resistance is worth to her in the act she is in; the usual where that is not known.</summary>
    public ResistWorth For(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_acts.KnownAct?.Difficulty is not { } difficulty || _data.Levels.Find(player.Area) is not { } here)
            return ResistWorth.Usual;
        var key = (here.Act, difficulty, player.Class, player.Level / LevelsAlike);
        if (_known is { } known && known.For == key)
            return known.Worth;
        var worth = Work(player, here.Act, difficulty);
        _known = (key, worth);
        return worth;
    }

    private ResistWorth Work(MainPlayer player, ActId act, Difficulty difficulty)
    {
        var areas = _data.Levels.Where(l => l.Act == act && l.MonsterLevelIn(difficulty) > 0).Select(l => l.Id).ToList();
        double Taken(StatId? with) => areas.Select(a => _threats.AssessArea(With(player, difficulty, with), a)).Sum(t => t.Packs.LifePerSecond + t.Encounter.LifePerSecond);
        var without = Taken(null);
        double Spared(StatId stat) => Math.Max(0, without - Taken(stat));
        var (fire, cold, lightning, poison) = (Spared(StatId.FireResist), Spared(StatId.ColdResist), Spared(StatId.LightningResist), Spared(StatId.PoisonResist));
        var usual = ResistWorth.Usual;
        var all = fire + cold + lightning + poison;
        if (all <= 0)
            return usual;
        double Shared(double before, double spared) => Math.Round(before / 2 + usual.Sum / 2 * spared / all, 2);
        var worth = new ResistWorth(Shared(usual.Fire, fire), Shared(usual.Cold, cold), Shared(usual.Lightning, lightning), Shared(usual.Poison, poison));
        _logger.LogInformation("Resistances by what this act's monsters do to her: fire {Fire}, cold {Cold}, lightning {Lightning}, poison {Poison} a point.",
            worth.Fire, worth.Cold, worth.Lightning, worth.Poison);
        return worth;
    }

    // Her with none of the four on her screen, but for the one tried.
    private static MainPlayer With(MainPlayer her, Difficulty difficulty, StatId? tried)
    {
        StatId[] four = [StatId.FireResist, StatId.ColdResist, StatId.LightningResist, StatId.PoisonResist];
        return her with
        {
            Stats = new StatList([.. her.Stats.Where(s => !four.Contains(s.Id)), .. four.Select(s => new Stat(s, GearValue.ResistPenalty(difficulty) + (s == tried ? Tried : 0)))]),
        };
    }
}
