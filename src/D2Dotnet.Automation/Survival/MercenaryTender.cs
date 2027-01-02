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
// routine's, MercenaryDead), the monsters near them, the trail's key moments (Proof) and the belt's surplus (the restock
// plan, Shop.Surplus's target). Its lines go through ILogger in the same words. Departure, and why: its times read the
// clock's time (the system's in the bot, as DateTime.UtcNow was), so a test can move it on.

/// <summary>The mercenary kept alive with their belt's potions, and their death noticed.</summary>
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
    private int? _fedAtLife;
    private (UnitId Id, int Life)? _mercenarySeen;

    // Their life as read when a potion was given (to see that it took), the units whose life read 50% or more (a reading
    // that moves: a new one read 24% in town, never changing, and was given four rejuvenations), and a pause.
    private (UnitId Id, int Life, DateTime At)? _mercenaryFed;
    private readonly HashSet<UnitId> _mercenaryReadsLife = [];
    private DateTime _mercenaryFeedingPausedUntil = DateTime.MinValue;

    // Whose life stood still, and at what, as the pause began: it moving again, or another mercenary, ends the pause.
    // (Seven of twelve such pauses ended in the mercenary's death, unhealed, their life falling all the while, and one went on over a revival and killed the next too, 93,600 gold; run4715
    // 20:48:55-20:50:10, 2 January 2027.)
    private (UnitId Id, int Life)? _stoodStill;

    /// <summary>The mercenary tended through <paramref name="reader"/> and <paramref name="input"/>.</summary>
    /// <param name="reader">The mercenary, the corpses and the belt.</param>
    /// <param name="input">The belt key given to the mercenary (Shift held).</param>
    /// <param name="keys">The game's key bindings (the belt's keys).</param>
    /// <param name="clock">The times of their potions.</param>
    /// <param name="mercenaryState">Whether the mercenary is dead (the town visits' state).</param>
    /// <param name="monsters">The monsters near them (counted at their death).</param>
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

    /// <summary>A new game: their unit id is another one.</summary>
    public void ForgetGame()
    {
        _mercenarySeen = null;
        (_mercenaryFed, _fedAtLife) = (null, null);
        _mercenaryReadsLife.Clear();
        _lives.Clear();
    }

    // Their life as it changed, the last six readings, and where they were: for what is told of their death.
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

    // "their life 92% 4.1 s, 40% 1.2 s before; round them 5 Balrog, 2 OblivionKnight; last potion 3.0 s before".
    private string LastMoments()
    {
        var round = _monsters.Enemies(_wasAt, 12).GroupBy(m => m.Class).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}").ToList();
        return FormattableString.Invariant($"their life {string.Join(", ", _lives.Where(l => l.Life > 0).Select(l => FormattableString.Invariant($"{l.Life}% {(Now() - l.At).TotalSeconds:F1} s")))} before; ")
            + $"round them {(round.Count == 0 ? "no monster" : string.Join(", ", round))}; "
            + (Now() - _mercenaryFedAt < TimeSpan.FromMinutes(1) ? FormattableString.Invariant($"their last potion {(Now() - _mercenaryFedAt).TotalSeconds:F1} s before") : "no potion in the last minute");
    }

    /// <summary>When they were last looked at (the clock's time): the heartbeat's <see cref="MercenaryGuard"/> looks only when nobody did lately.</summary>
    public DateTime LastTended { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// The mercenary kept alive: below three quarters of their life, a healing potion from their belt (Shift and the belt key
    /// give it to them), one after another as each has worked; below half one every 2.5 s, and a rejuvenation when a pack is
    /// round them or they are below a quarter, unless it is their last and their own life is in question; not their last two of either unless they are below a
    /// quarter and their own life is not in question (then one of each stays theirs). Their death is logged with a screenshot. (Nothing healed them before: they died again and again in
    /// the Chaos Sanctuary under Amplify Damage and Decrepify, and every new one cost gold.)
    /// </summary>
    /// <param name="player">Them, as just read.</param>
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
            Log(_logger, $"The mercenary died in {player.Area} (their life was {seen.Life}% a moment before; {_monsters.Enemies(player.Position, 15).Count()} monsters near them). {LastMoments()}.");
            _lives.Clear();
            (_mercenaryState.MercenaryDead, _mercenaryState.MercenaryDiedAt, _mercenaryState.DiedIn) = (true, Now(), player.Area.GetAct());
            _proof("the mercenary died");
        }

        if (life > 0)
            _mercenaryState.AliveSince ??= Now();
        if (life > 0)
            (_mercenaryState.MercenaryDead, _mercenaryState.NeededAgainstImmunes, _mercenaryState.BossNeedsThem, _mercenaryState.NeededForBoss, _mercenaryState.TriesMissed, _mercenaryState.HoldsTheWay) = (false, false, false, false, 0, false);
        _mercenarySeen = mercenary is null ? _mercenarySeen is { } last && _reader.ReadCorpses().Any(c => c.Id == last.Id) ? (last.Id, 0) : null : (mercenary.Id, life);
        if (mercenary is not null && life >= 50)
            _mercenaryReadsLife.Add(mercenary.Id);

        // Their life reads exactly as it did when they got the last potion: a reading that stands still is not to be trusted;
        // none for two minutes. (Lower, it moves: the blows took more than the potion gave. Read as a potion that did not
        // take, they were left without for two minutes in the middle of a pack: 13 of 33 potions, and 7 of their 9 deaths in
        // runs 2640 to 2665 fell within those two minutes; not one of the 13 readings had stood still.)
        // (Judged only when no monster is near them and the potion has had time to show: run2777 and run2778 (2026-12-15)
        // paused their potions five times in the Chaos Sanctuary, at 72%, 61%, 68%, 71% and 67% 1.5 s after a potion, theirs
        // life held by the potion against the Doom Knights' blows; they died 17 to 77 s later each time, unhealed.)
        // (Nor in town, where it stands still: given one at 64 % as the character left Baal's throne room, and "still reads 64%" at home nine seconds later; run4722 22:06:02-22:06:11,
        // 2 January 2027.)
        if (player.Area.IsTown())
            _mercenaryFed = null;
        if (_mercenaryFed is { } fed && Now() - fed.At > StillAfter)
        {
            if (mercenary?.Id == fed.Id && life == fed.Life && !_lives.Any(l => l.At > fed.At)
                && !_monsters.Enemies(mercenary.Position, PackWithin).Any())
            {
                _mercenaryFeedingPausedUntil = Now().AddMinutes(2);
                _stoodStill = (fed.Id, life);
                Log(_logger, $"The mercenary's life still reads {life}% after a potion: no more potions for them for two minutes.");
            }

            _mercenaryFed = null;
        }

        if (_stoodStill is { } stood && mercenary is not null && life > 0 && (mercenary.Id != stood.Id || life != stood.Life))
            (_stoodStill, _mercenaryFeedingPausedUntil) = (null, DateTime.MinValue);

        if (mercenary is null || life is 0 or >= HealBelow || player.Area.IsTown() || !_mercenaryReadsLife.Contains(mercenary.Id)
            || Now() < _mercenaryFeedingPausedUntil || Now() - _mercenaryFedAt < (life < 50 ? Between : Works))
            return;
        var inventory = _reader.ReadInventory();
        var belt = inventory.Belt;
        var healing = belt.Items.Count(i => i.IsHealingPotion);
        var pack = life < 50 ? _monsters.Enemies(mercenary.Position, PackWithin).Count() : 0;
        // (Their own come first: two healing and two rejuvenations stay in the belt for them whatever their life. In the first try of
        // the Chaos Sanctuary they were given 2 healing and 3 rejuvenations in under three minutes, and their healing ran out.)
        // (None for them at all where the character themselves has needed them lately, their reserve grown above its base by their own drinks: in
        // the Chaos Sanctuary, run2735, they were given 3 rejuvenations and 14 healing potions while the character drank 15 and left the game
        // six times with none or too little left; their healing potions gave 23 to 41 a second against 77 to 335 lost, theirs
        // healing potions cost their little there, their rejuvenations a way out each.)
        // (Weighed against theirs: below a quarter of their life, with theirs out of question, one of each stays theirs instead of two,
        // and their grown reserve does not hold their rejuvenation back. In run2777 they lay at 14% to 6% for 3.3 s among Doom Knights
        // and Venom Lords, their life at 73%, and got nothing: their last two were kept. They are the one who hurts what resists them.)
        var theirNeedFirst = life < 25 && (player.LifePercent ?? 0) >= OwnLifeSafe;
        var kept = theirNeedFirst ? 1 : KeptForCharacter;
        // (Healing potions in the bag refill the belt, so they are the character's reserve as well: the mercenary fell with one healing potion left
        // in the belt and nine in the bag, the character at 89% life; run3984 09:01:30, 24 December 2026. One stays in the belt while
        // the character's own life is in question.)
        var spare = inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
        var theCharacterNeedsThem = !theirNeedFirst && _plan.Rejuvenations > Town.ProfileRestockPlan.Rejuvenations;
        var rejuvenations = belt.Items.Count(i => i.IsRejuvenationPotion);
        // (With the character's own life out of question, a rejuvenation in the belt stands in for one of the healing potions: refused one of two at
        // 47% life, the mercenary was given a rejuvenation at 18% four seconds later, the dearer potion; run3986 09:41:54, 24 December 2026.)
        var ownSafe = (player.LifePercent ?? 0) >= OwnLifeSafe;
        var healingKept = Math.Min(kept, Math.Max(ownSafe ? 0 : 1, kept - spare - (ownSafe && rejuvenations > 0 ? 1 : 0)));
        // (Above half their life they can wait: half of what the belt holds of them stays for the character then, but for those the bag refills it with.
        // Six of the eight went to a guard at 71, 67, 60, 46, 46 and 65 % within half a minute; twenty seconds later the character stood at 53 % with
        // none, and was driven out at 28 %; run4214 03:29:25-03:30:36, 27 December 2026.)
        // (Nor more than that half while they lose faster than a potion gives, their life lower than at the last one: seven in 17 seconds at 34, 12, 28, 23 and
        // 38 % among the High Council, the mercenary dead all the same, and the character killed with none left; run4215 03:45:16-32 and 03:46:39.)
        var outpaced = _fedAtLife is { } fedAt && life < fedAt && Now() - _mercenaryFedAt < Works;
        // (And that half whatever theirs, the bag's not counted, while the character has needed rejuvenations lately: eight of the twelve drunk among the Ancients went to the
        // mercenary, the last two at 67 and 31 %, and two seconds later the character left the game with none in the belt; run4272 18:58:20-18:59:00, 27 December 2026.)
        // (What the bag holds beyond another such half is for them all the same, when they are below half their life and the character is well: refused at 35 % with four in the belt and eight in
        // the bag, the character at full life, and dead four seconds later, 44,460 gold after 50 s; run4684 14:42:39, 2 January 2027.)
        var half = _plan.BeltLayout().Count(c => c == PotionType.Healing) * BeltRows / 2;
        var refills = !theCharacterNeedsThem ? spare : life < 50 && ownSafe ? Math.Max(0, spare - half) : 0;
        if (life >= 50 || outpaced || theCharacterNeedsThem)
            healingKept = Math.Max(healingKept, half - refills);
        // (The second last too stays for a character who has needed them lately: three full ones of four in 16 seconds at 21, 23 and 16 % went to the mercenary by the Black
        // Marsh, and five minutes later the character left the tower at 47 % with none; run4319 06:27:19-06:27:35 and 06:32:46, 28 December 2026.)
        var neededLately = _plan.Rejuvenations > Town.ProfileRestockPlan.Rejuvenations;
        var rejuvenation = (life < 25 || pack >= Pack) && !theCharacterNeedsThem && rejuvenations > (neededLately ? KeptForCharacter : kept)
            ? belt.FindPotion(PotionType.Rejuvenation, largest: false) : null;
        var potion = rejuvenation ?? (healing > healingKept ? _plan.Surplus(belt, PotionType.Healing) ?? belt.FindPotion(PotionType.Healing) : null);
        if (potion is null || _keys().UseBelt[potion.Position.X].VirtualKey() is not { } key)
        {
            if (life < 50 && Now() - _toldNoneAt > TimeSpan.FromSeconds(5))
            {
                _toldNoneAt = Now();
                Log(_logger, $"The mercenary's life is {life}%, and no potion for them: {healing} healing and {rejuvenations} rejuvenations in the belt, {spare} healing in the bag, their life {player.LifePercent}%{(theCharacterNeedsThem ? ", the character has needed rejuvenations lately" : "")}.");
            }

            return;
        }

        _input.ShiftPressKey(key);
        (_mercenaryFedAt, _fedAtLife) = (Now(), life);
        _mercenaryFed = (mercenary.Id, life, Now());
        Log(_logger, $"The mercenary's life is {life}%: gave them a {potion.Class} from belt column {potion.Position.X + 1}.");
    }

    // A healing potion works slowly (misc.txt: a Greater one 180 life over 7.7 s, some 2% of theirs a second), a rejuvenation at
    // once. Among 11 to 15 Doom Knights they lost 7 to 20% a second: in runs 2691 to 2695 (2026-12-14) they died three times
    // with healing potions given at 26%, 25%, 18%, 19%, 45% and 18%, none of which they lived to drink up. So they are given
    // early, when they can still tell, and from half their life down, in a pack, only what heals at once.
    internal const int HealBelow = 75;

    private const int Pack = 4, PackWithin = 8, KeptForCharacter = 2, OwnLifeSafe = 60, BeltRows = 4;
    private static readonly TimeSpan StillAfter = TimeSpan.FromSeconds(4);
    private DateTime _toldNoneAt = DateTime.MinValue;
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2.5), Works = TimeSpan.FromSeconds(7);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
