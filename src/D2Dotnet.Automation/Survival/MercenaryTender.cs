using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim from the SampleBot's Bot.Survival (Bot.Survival.cs) at stage 69 (step 5) of the architecture's migration, with
// its comments: TendMercenary and its five fields, the FieldUpkeep's part at each step. What it asked of the bot is given
// to it: the reader, the input and the key bindings (the belt's keys), the clock, the mercenary's state (the town
// routine's, MercenaryDead), the monsters near her, the trail's key moments (Proof) and the belt's surplus (the restock
// plan, Shop.Surplus's target). Its lines go through ILogger in the same words. Departure, and why: its times read the
// clock's time (the system's in the bot, as DateTime.UtcNow was), so a test can move it on.

/// <summary>The mercenary kept alive with her belt's potions, and his death noticed.</summary>
public sealed partial class MercenaryTender
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly IGameClock _clock;
    private readonly MercenaryState _mercenaryState;
    private readonly MonsterQueries _monsters;
    private readonly Action<string> _proof;
    private readonly IRestockPlan _plan;
    private readonly ILogger _logger;

    private DateTime _mercenaryFedAt = DateTime.MinValue;
    private (UnitId Id, int Life)? _mercenarySeen;

    // His life as read when a potion was given (to see that it took), the units whose life read 50% or more (a reading
    // that moves: a new one read 24% in town, never changing, and was given four rejuvenations), and a pause.
    private (UnitId Id, int Life, DateTime At)? _mercenaryFed;
    private readonly HashSet<UnitId> _mercenaryReadsLife = [];
    private DateTime _mercenaryFeedingPausedUntil = DateTime.MinValue;

    /// <summary>The mercenary tended through <paramref name="reader"/> and <paramref name="input"/>.</summary>
    /// <param name="reader">The mercenary, the corpses and the belt.</param>
    /// <param name="input">The belt key given to the mercenary (Shift held).</param>
    /// <param name="keys">The game's key bindings (the belt's keys).</param>
    /// <param name="clock">The times of his potions.</param>
    /// <param name="mercenaryState">Whether the mercenary is dead (the town visits' state).</param>
    /// <param name="monsters">The monsters near her (counted at his death).</param>
    /// <param name="proof">Pictures a key moment in the trail (the mercenary's death).</param>
    /// <param name="plan">The belt's surplus healing potion.</param>
    /// <param name="logger">Where its lines go.</param>
    public MercenaryTender(GameReader reader, IGameInput input, Func<KeyBindings> keys, IGameClock clock, MercenaryState mercenaryState,
        MonsterQueries monsters, Action<string> proof, IRestockPlan plan, ILogger<MercenaryTender>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(mercenaryState);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(plan);
        (_reader, _input, _keys, _clock, _mercenaryState, _monsters, _proof, _plan) = (reader, input, keys, clock, mercenaryState, monsters, proof, plan);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>A new game: his unit id is another one.</summary>
    public void ForgetGame()
    {
        _mercenarySeen = null;
        _mercenaryFed = null;
        _mercenaryReadsLife.Clear();
        _lives.Clear();
    }

    // His life as it changed, the last six readings, and where he was: for what is told of his death.
    private readonly Queue<(int Life, DateTime At)> _lives = [];
    private Point _wasAt;

    private void NoteLife(Monster mercenary, int life)
    {
        _wasAt = mercenary.Position;
        if (_lives.Count > 0 && _lives.Last().Life == life)
            return;
        _lives.Enqueue((life, Now()));
        while (_lives.Count > 6)
            _lives.Dequeue();
    }

    // "his life 92% 4.1 s, 40% 1.2 s before; round him 5 Balrog, 2 OblivionKnight; last potion 3.0 s before".
    private string LastMoments()
    {
        var round = _monsters.Enemies(_wasAt, 12).GroupBy(m => m.Class).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}").ToList();
        return FormattableString.Invariant($"his life {string.Join(", ", _lives.Where(l => l.Life > 0).Select(l => FormattableString.Invariant($"{l.Life}% {(Now() - l.At).TotalSeconds:F1} s")))} before; ")
            + $"round him {(round.Count == 0 ? "no monster" : string.Join(", ", round))}; "
            + (Now() - _mercenaryFedAt < TimeSpan.FromMinutes(1) ? FormattableString.Invariant($"his last potion {(Now() - _mercenaryFedAt).TotalSeconds:F1} s before") : "no potion in the last minute");
    }

    /// <summary>When he was last looked at (the clock's time): the heartbeat's <see cref="MercenaryGuard"/> looks only when nobody did lately.</summary>
    public DateTime LastTended { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// The mercenary kept alive: below three quarters of his life, a healing potion from her belt (Shift and the belt key
    /// give it to him), one after another as each has worked; below half one every 2.5 s, and a rejuvenation when a pack is
    /// round him or he is below a quarter, unless it is her last and her own life is in question; not her last two of either unless he is below a
    /// quarter and her own life is not in question (then one of each stays hers). His death is logged with a screenshot. (Nothing healed him before: he died again and again in
    /// the Chaos Sanctuary under Amplify Damage and Decrepify, and every new one cost gold.)
    /// </summary>
    /// <param name="player">Her, as just read.</param>
    public void TendMercenary(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        LastTended = Now();
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        var life = mercenary?.LifePercent ?? 0;
        if (life > 0)
            NoteLife(mercenary!, life);
        if (_mercenarySeen is { } seen && (mercenary is null || mercenary.Id == seen.Id) && life == 0 && seen.Life > 0
            && !player.Area.IsTown() && (mercenary is not null || _reader.ReadCorpses().Any(c => c.Id == seen.Id)))
        {
            Log(_logger, $"The mercenary died in {player.Area} (his life was {seen.Life}% a moment before; {_monsters.Enemies(player.Position, 15).Count()} monsters near her). {LastMoments()}.");
            _lives.Clear();
            (_mercenaryState.MercenaryDead, _mercenaryState.MercenaryDiedAt) = (true, Now());
            _proof("the mercenary died");
        }

        if (life > 0)
            (_mercenaryState.MercenaryDead, _mercenaryState.NeededAgainstImmunes, _mercenaryState.NeededForBoss) = (false, false, false);
        _mercenarySeen = mercenary is null ? _mercenarySeen is { } last && _reader.ReadCorpses().Any(c => c.Id == last.Id) ? (last.Id, 0) : null : (mercenary.Id, life);
        if (mercenary is not null && life >= 50)
            _mercenaryReadsLife.Add(mercenary.Id);

        // His life reads exactly as it did when he got the last potion: a reading that stands still is not to be trusted;
        // none for two minutes. (Lower, it moves: the blows took more than the potion gave. Read as a potion that did not
        // take, he was left without for two minutes in the middle of a pack: 13 of 33 potions, and 7 of his 9 deaths in
        // runs 2640 to 2665 fell within those two minutes; not one of the 13 readings had stood still.)
        // (Judged only when no monster is near him and the potion has had time to show: run2777 and run2778 (2026-12-15)
        // paused his potions five times in the Chaos Sanctuary, at 72%, 61%, 68%, 71% and 67% 1.5 s after a potion, his
        // life held by the potion against the Doom Knights' blows; he died 17 to 77 s later each time, unhealed.)
        if (_mercenaryFed is { } fed && Now() - fed.At > StillAfter)
        {
            if (mercenary?.Id == fed.Id && life == fed.Life && !_lives.Any(l => l.At > fed.At)
                && !_monsters.Enemies(mercenary.Position, PackWithin).Any())
            {
                _mercenaryFeedingPausedUntil = Now().AddMinutes(2);
                Log(_logger, $"The mercenary's life still reads {life}% after a potion: no more potions for him for two minutes.");
            }

            _mercenaryFed = null;
        }

        if (mercenary is null || life is 0 or >= HealBelow || player.Area.IsTown() || !_mercenaryReadsLife.Contains(mercenary.Id)
            || Now() < _mercenaryFeedingPausedUntil || Now() - _mercenaryFedAt < (life < 50 ? Between : Works))
            return;
        var belt = _reader.ReadInventory().Belt;
        var healing = belt.Items.Count(i => i.IsHealingPotion);
        var pack = life < 50 ? _monsters.Enemies(mercenary.Position, PackWithin).Count() : 0;
        // (Her own come first: two healing and two rejuvenations stay in the belt for her whatever his life. In the first try of
        // the Chaos Sanctuary he was given 2 healing and 3 rejuvenations in under three minutes, and her healing ran out.)
        // (None for him at all where she herself has needed them lately, her reserve grown above its base by her own drinks: in
        // the Chaos Sanctuary, run2735, he was given 3 rejuvenations and 14 healing potions while she drank 15 and left the game
        // six times with none or too little left; her healing potions gave 23 to 41 a second against 77 to 335 lost, his
        // healing potions cost her little there, his rejuvenations a way out each.)
        // (Weighed against hers: below a quarter of his life, with hers out of question, one of each stays hers instead of two,
        // and her grown reserve does not hold his rejuvenation back. In run2777 he lay at 14% to 6% for 3.3 s among Doom Knights
        // and Venom Lords, her life at 73%, and got nothing: her last two were kept. He is the one who hurts what resists her.)
        var hisNeedFirst = life < 25 && (player.LifePercent ?? 0) >= HerLifeSafe;
        var kept = hisNeedFirst ? 1 : KeptForHer;
        var sheNeedsThem = !hisNeedFirst && _plan.Rejuvenations > Town.ProfileRestockPlan.Rejuvenations;
        var rejuvenations = belt.Items.Count(i => i.IsRejuvenationPotion);
        var rejuvenation = (life < 25 || pack >= Pack) && !sheNeedsThem && rejuvenations > kept
            ? belt.FindPotion(PotionType.Rejuvenation, largest: false) : null;
        var potion = rejuvenation ?? (healing > kept ? _plan.Surplus(belt, PotionType.Healing) ?? belt.FindPotion(PotionType.Healing) : null);
        if (potion is null || _keys().UseBelt[potion.Position.X].VirtualKey() is not { } key)
        {
            if (life < 50 && Now() - _toldNoneAt > TimeSpan.FromSeconds(5))
            {
                _toldNoneAt = Now();
                Log(_logger, $"The mercenary's life is {life}%, and no potion for him: {healing} healing and {rejuvenations} rejuvenations in her belt, her life {player.LifePercent}%{(sheNeedsThem ? ", she has needed rejuvenations lately" : "")}.");
            }

            return;
        }

        _input.ShiftPressKey(key);
        _mercenaryFedAt = Now();
        _mercenaryFed = (mercenary.Id, life, Now());
        Log(_logger, $"The mercenary's life is {life}%: gave him a {potion.Class} from belt column {potion.Position.X + 1}.");
    }

    // A healing potion works slowly (misc.txt: a Greater one 180 life over 7.7 s, some 2% of his a second), a rejuvenation at
    // once. Among 11 to 15 Doom Knights he lost 7 to 20% a second: in runs 2691 to 2695 (2026-12-14) he died three times
    // with healing potions given at 26%, 25%, 18%, 19%, 45% and 18%, none of which he lived to drink up. So they are given
    // early, when they can still tell, and from half his life down, in a pack, only what heals at once.
    private const int HealBelow = 75, Pack = 4, PackWithin = 8, KeptForHer = 2, HerLifeSafe = 60;
    private static readonly TimeSpan StillAfter = TimeSpan.FromSeconds(4);
    private DateTime _toldNoneAt = DateTime.MinValue;
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2.5), Works = TimeSpan.FromSeconds(7);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
