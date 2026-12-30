using D2Dotnet.Game;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Farming;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's GoldFarmQuest (GoldFarmQuest.cs), moved
// verbatim. Its statics (the request, the target, the farming) are the IFundsRequests blackboard's; its constants and
// spots GoldFarmOptions'; bot.NoPotions, ObjectReach and PickupReach are set and put back through the FarmingMode.
// Stage 69 (step 17): the ILegacyFarming seam is retired; the roles it forwarded to are the FarmRoles (the reads, the act's
// map, the travel, the explore, the pick-up, the new game), their read, the waypoints on record and the town visit.

/// <summary>When and where gold is farmed.</summary>
public sealed class GoldFarmOptions
{
    /// <summary>What repairs and potions take of them when the character is broke.</summary>
    public const int DefaultStopAt = 5_000;

    // Everything waits for gold below 1,000 past level 10 (quests, rewards, waypoints): no repair, no potion.

    /// <summary>Farming starts below this much gold (carried and stashed).</summary>
    public int StartBelow { get; set; } = 1_000;

    /// <summary>What the character is to have for repairs and potions when broke (how far it is farmed: <see cref="FundsGoal"/>).</summary>
    public int StopAt { get; set; } = DefaultStopAt;

    /// <summary>Not below this level.</summary>
    public int FromLevel { get; set; } = 11;

    /// <summary>
    /// How far a spot's monsters are under their level at the least: far enough to be easy, as no potions are bought for the
    /// farming. (It was 2, the guides' margin for players drinking them. Sorceress, Nightmare: level 58 against the tombs'
    /// 49, some 1,200 rounds in a row cut short and several deaths; against the Sewers' 43 and the Pit's 39, paid.)
    /// </summary>
    public int BelowCharacter { get; set; } = 12;

    /// <summary>
    /// The same in Normal, where nothing lowers their resistances and the character has fought through these very levels on
    /// the way: less, as the gold grows with the monsters' level. One that proves too hard is passed over all the same
    /// (<see cref="PoorRounds"/>).
    /// </summary>
    // (With 12, a Druid of level 23 with Act 3 done went to the Catacombs, monster level 11, for a mercenary of 13,269 gold:
    // run3870 19:54:48, 22 December 2026. The Catacombs paid some 300 a minute over 22 hunts, the tombs 740 over three.)
    public int BelowCharacterInNormal { get; set; } = 5;

    /// <summary>The same in Hell, whose easiest monsters are of level 71; with none so far below them, the lowest spot is farmed all the same.</summary>
    // (The user, 28 December 2026: "Why is the druid looking for gold in Nightmare when Hell difficulty is available?" With 12, nobody under level 83 farmed in Hell, whatever they had
    // beaten there. A Sorceress of level 75 to 78 made some 2,800 gold a minute in Hell's Jail over 22 hunts and some 2,900 in Nightmare over 20: runs 4229 to 4301.)
    // (With 0, a Trap Assassin who had just reached level 80 went to the tombs, monster level 80, in place of the Jail, 71: out of a kept game twice in three minutes for 0 gold, a seal
    // boss's death and two open seals lost with it; run4513 12:33-12:38, 30 December 2026. In all of Hell's hunts the Jail paid 4,850 a minute over 151, one in five of them nothing, and
    // the tombs 3,200 over 16, nearly half of them nothing.)
    public int BelowCharacterInHell { get; set; } = 5;

    /// <summary>True when a spot with monsters of <paramref name="monsterLevel"/> is easy for a character of <paramref name="level"/>.</summary>
    internal bool IsEasy(Difficulty difficulty, int monsterLevel, int level) =>
        monsterLevel <= level - difficulty switch
        {
            Difficulty.Normal => BelowCharacterInNormal,
            Difficulty.Hell => BelowCharacterInHell,
            _ => BelowCharacter,
        };

    /// <summary>Rounds in a row that earned too little (<see cref="EarnsAtLeast"/>) after which a spot is passed over for an easier one.</summary>
    public int PoorRounds { get; set; } = 2;

    /// <summary>What a round that ended early must have earned (the loot sold, the potions and repairs paid) to count as a good one.</summary>
    public int EarnsAtLeast { get; set; } = 500;

    // Level after level from one waypoint, 4 to 6 packs with a leader in each (levels.txt, MonUMin(N) and MonUMax(N)), where
    // the Sewers have 3 to 4: what a hunt for champions and uniques alone looks for.
    private static AreaId[] Jail => [AreaId.JailLevel1, AreaId.JailLevel2, AreaId.JailLevel3];
    private static AreaId[] Catacombs => [AreaId.CatacombsLevel2, AreaId.CatacombsLevel3];

    // (All seven, not three: one new game and one way from the waypoint for twice the leaders.)
    private static AreaId[] Tombs =>
    [
        AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3, AreaId.TalRashasTomb4, AreaId.TalRashasTomb5, AreaId.TalRashasTomb6, AreaId.TalRashasTomb7,
    ];

    /// <summary>
    /// The guides' farming spots by difficulty (SegmentNext, "Best Farming Areas by Level", read 2026-11-30): each a run
    /// of areas cleared in turn.
    /// </summary>
    public IReadOnlyDictionary<Difficulty, AreaId[][]> Spots { get; set; } = new Dictionary<Difficulty, AreaId[][]>
    {
        [Difficulty.Normal] =
        [
            [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.SewersLevel1Act2], [AreaId.SwampyPitLevel1, AreaId.SwampyPitLevel2, AreaId.SwampyPitLevel3],
            // (The guides' Nightmare and Hell loot spot, and the levelling guides' Normal one.)
            [AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3], Jail, Catacombs,
        ],
        [Difficulty.Nightmare] =
        [
            [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.Mausoleum, AreaId.Crypt],
            [AreaId.SewersLevel1Act2, AreaId.SewersLevel2Act2, AreaId.SewersLevel3Act2],
            Tombs, Jail, Catacombs,
        ],
        [Difficulty.Hell] =
        [
            [AreaId.Mausoleum], [AreaId.BurialGrounds], [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.SewersLevel2Act2],
            Tombs, Jail, Catacombs, [AreaId.RuinedFane], [AreaId.RuinedTemple],
            [AreaId.FlayerDungeonLevel3], [AreaId.RiverOfFlame], [AreaId.ChaosSanctuary],
        ],
    };
}

/// <summary>
/// Gold farming: with less than <see cref="GoldFarmOptions.StartBelow"/> gold (carried and stashed) from
/// <see cref="GoldFarmOptions.FromLevel"/>, or a purchase asked for through <see cref="IFundsRequests"/>, the guide's
/// farming spots of their difficulty are cleared (their loot picked up and sold) until the character has the target. Nothing else goes
/// on meanwhile: broke, the character cannot repair or buy potions (a broken shield, an empty belt, 17 gold). The spot is the
/// guides' one with the highest monster level the character can clear (their level less <see cref="GoldFarmOptions.BelowCharacter"/>, in Normal <see cref="GoldFarmOptions.BelowCharacterInNormal"/>, in Hell <see cref="GoldFarmOptions.BelowCharacterInHell"/>), the lowest when none is: items and gold
/// drops grow with the monster level, and selling items is the guides' main source of gold (Touch, Tap, Play, "How to
/// Farm Gold"). A spot that does not pay (rounds in a row cut short that earned nothing) is passed over for the next
/// easier one until the character levels: what the character can clear depends on their gear, their mercenary and their potions, not on the
/// level alone. A new game between rounds brings the monsters back.
/// </summary>
public sealed partial class GoldFarmRun : IFundsActivity
{
    private readonly StepScope _steps = new();

    /// <summary>The hunt, its time and its tally (null: none told).</summary>
    public GoldHunt? Hunt { get; init; }

    /// <summary>What a town visit needs of their gold: under it the character is broke whatever <see cref="GoldFarmOptions.StartBelow"/> says, and is farmed for twice it.</summary>
    public Upkeep? Upkeep { get; init; }

    /// <summary>Where the hunt's title is told again as the gold comes in (<see cref="Diagnostics.ActivityStarted"/>); null: it is told once, as the hunt begins.</summary>
    public Diagnostics.IAutomationEvents? Events { get; init; }

    /// <summary>
    /// Whether a boss's level is gone back to through the portal left standing (null: never). No hunt begins then,
    /// however little gold there is: the boss keeps the life it lost only as long as this game lasts, and a healer in town
    /// gives life and mana back for nothing. Only where a hunt leaves the game as it is (<see cref="KeepsGame"/>, a spot left in it) is gold for potions
    /// farmed first.
    /// </summary>
    public Func<bool>? BossWaits { get; init; }

    /// <summary>
    /// True while what is done in the game the character is in is lost with it (the seals open in the Chaos Sanctuary): no new game is begun
    /// while a spot is left that was not emptied in this one. Null: never.
    /// </summary>
    public Func<bool>? KeepsGame { get; init; }

    /// <summary>
    /// True while something waits that is lost with time (a hurt boss, whose life comes back): farming stops at what the purchase needs then, not at
    /// the more that is farmed for otherwise. Null: never.
    /// </summary>
    public Func<bool>? Hurries { get; init; }

    private readonly FarmRoles _roles;
    private readonly HeartbeatPlayer _player;
    private readonly IWaypointRegistry _waypoints;
    private readonly IMessageBus _bus;
    private readonly FarmingMode _mode;
    private readonly GameDatabase _data;
    private readonly IFundsRequests _funds;
    private readonly GoldFarmOptions _options;
    private readonly ILogger _logger;

    // The poor rounds in a row by spot (its difficulty and its first area), counted at this level of theirs.
    private readonly Dictionary<(Difficulty Difficulty, AreaId Area), int> _poorRounds = [];
    private int _countedAt;

    // Their gold when last read, for the title.
    private int _held;

    // The round before: its spot, the gold the character had at its start, and whether it was cleared to the end.
    private ((Difficulty Difficulty, AreaId Area) Spot, int Gold, bool Cleared, string? For)? _lastRound;

    /// <summary>A gold farm run through <paramref name="roles"/>, answering <paramref name="funds"/>.</summary>
    /// <param name="roles">The reads, the travel, the explore, the pick-up and the new game.</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="waypoints">The acts the character has been in.</param>
    /// <param name="bus">The commands' bus: the town visit after a round (the loot sold).</param>
    /// <param name="mode">The field's settings while the character farms.</param>
    /// <param name="data">The levels' acts and monster levels.</param>
    /// <param name="funds">The purchases waiting for gold.</param>
    /// <param name="options">When and where gold is farmed.</param>
    /// <param name="logger">The log lines.</param>
    public GoldFarmRun(FarmRoles roles, HeartbeatPlayer player, IWaypointRegistry waypoints, IMessageBus bus, FarmingMode mode, GameDatabase data,
        IFundsRequests funds, GoldFarmOptions? options = null, ILogger<GoldFarmRun>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(funds);
        (_roles, _player, _waypoints, _bus, _mode, _data, _funds) = (roles, player, waypoints, bus, mode, data, funds);
        _options = options ?? new GoldFarmOptions();
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public string Title => _funds is IFundsGoal { Goal: { } goal } ? $"Gold for {goal.ForWhat}: {_held:N0} of {goal.Target:N0}{(goal.Needed > 0 ? $" ({goal.Needed:N0} needed)" : "")}" : "Gold farming";

    /// <inheritdoc/>
    public string LogName => "GoldFarming";

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True unless gold is (to be) farmed; starts and ends the farming as the gold falls and rises.</summary>
    public bool IsDone(ActivityContext context)
    {
        if (_roles.Reader.ReadMainPlayer() is not { } player || player.Level < _options.FromLevel)
            return true;
        var gold = Gold();
        // (Home from Diablo at 55 % by portal, with 10,450 gold: the mercenary brought back and the belt filled took all but 3,300,
        // less than the next visit needs, and the character went off to the tombs for 22,062, five seals and half of Diablo's life
        // lost with the game; run3881 22:47:33, 22 December 2026. What a request waits for is farmed for after the boss.)
        // (Nor when broke: Osmund had Duriel at 51 % after four trips home and 771 gold after the potions, and left for the Catacombs;
        // run3908 10:33:49, 23 December 2026. Rounds that take nothing off the boss count as tries and end it.)
        // (But not back to it with an empty belt where a round leaves that boss as it is: three trips to town from the Infector of Souls bought no potion with 1,998 gold, and the
        // character stood before it without mana or healing, 94 % to 31 % of their life in 2 s, two bosses' deaths lost with the game; run4063 05:42:09-05:44:09,
        // 25 December 2026.)
        var upkeep = Upkeep?.Gold() ?? 0;
        var bossFirst = false;
        if (!_funds.Farming && BossWaits?.Invoke() == true)
        {
            // (Nor with the gold that fills the belt: seven potions in it before the shop and 10,469 gold, 4,800 of which filled it five seconds later, and the character
            // was off to the Jail for 38,838, Baal's second wave down to its cold mages; run4301 03:11:50-03:11:56, 28 December 2026.)
            if (gold >= Math.Max(_options.StartBelow, Math.Min(upkeep * 3 / 4, Upkeep?.ToFill() ?? int.MaxValue)) || KeepsGame?.Invoke() != true || !FullSpotLeft()
                || _roles.Reader.ReadInventory().Belt is { } belt && belt.Items.Count >= belt.Rows * 2)
                return true;
            // (Not with half a belt of them. For the potions alone, whatever else waits for gold. Mephisto left at 70 % with the portal beside them and the belt just filled, 14,150 gold, and
            // the character off to the Jail for the mercenary's 161,420; run4238 09:06:22, 27 December 2026.)
            _funds.Withdraw();
            bossFirst = true;
        }

        // Broke: what the character pays for then is the repairs and potions.
        // (Under their upkeep the shops sell them no potions: run 3552, 2,752 gold in Hell, farming only under 1,000, and an empty belt.)
        if (!_funds.Farming && _funds.Open is null && gold < Math.Max(_options.StartBelow, upkeep))
            _funds.Request(bossFirst ? Math.Max(_options.StartBelow, upkeep) : Math.Max(_options.StopAt, 2 * upkeep), "repairs and potions");
        if (_funds.Open is not null && !Enough(gold))
        {
            _funds.BeginFarming();
        }
        else if (_funds.Open is not null)
        {
            _funds.Withdraw();
        }
        else if (_funds.Farming && Enough(gold))
        {
            _funds.Satisfied();
            Hunt?.Done();
            Log(_logger, $"Gold: {gold}: done farming.");
        }

        return !_funds.Farming;
    }

    /// <summary>One round: the spot cleared, the loot sold in town, a new game; cut short once the gold is there.</summary>
    /// <remarks>Where every spot of the difficulty played is too hard, and they brought nothing, the rounds are played in the difficulty below until the gold is there.</remarks>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        CountLastRound();
        _onRound = true;
        try
        {
            await (Below() is { } lower ? RoundsBelow(lower, cancellationToken) : Round(cancellationToken)).ConfigureAwait(false);
        }
        finally
        {
            _onRound = false;
        }
    }

    // The difficulty below, only once the spot gone to in this one was cut short round after round for nothing, and one down there is easy.
    // (Hell's lowest spot, the Jail at monster level 71, seven rounds in a row for a Sorceress of level 62, five of them out within half a minute with less gold
    // than before; run4194 23:26:57-23:36:22, 26 December 2026. Never on the levels alone: what a round brings tells it.)
    private Difficulty? Below()
    {
        var here = _roles.Act.Act.Difficulty;
        if (here == Difficulty.Normal || KeepsGame?.Invoke() == true)
            return null;
        var level = _player.Player().Level;
        if (_poorRounds.GetValueOrDefault((here, SpotsBestFirst()[0][0])) < _options.PoorRounds)
            return null;
        return _options.Spots[here - 1].Any(s => _options.IsEasy(here - 1, _data.Levels.Find(s[0])?.MonsterLevelIn(here - 1) ?? 0, level)) ? here - 1 : null;
    }

    // Round after round in the difficulty below, until the gold is there or a round brings next to nothing, and back.
    private Task RoundsBelow(Difficulty lower, CancellationToken cancellationToken)
    {
        Log(_logger, $"Every spot of {_roles.Act.Act.Difficulty} threw the character out for nothing: the gold is farmed in {lower}.");
        return _roles.NewGames.ThereAndBackAsync(_roles.Reader, _roles.Steps, _roles.Act.Act.Difficulty, lower, async () =>
        {
            int before;
            do
            {
                before = Gold();
                await Round(cancellationToken).ConfigureAwait(false);
            }
            while (!Enough() && Gold() - before >= _options.EarnsAtLeast);
        }, cancellationToken);
    }

    // The round: the journeys, the exploring, the town visit and the new game awaited in its marks.
    private async Task Round(CancellationToken cancellationToken)
    {
        CountLastRound();
        var spot = Spot();
        _lastRound = ((_roles.Act.Act.Difficulty, spot[0]), Gold(), false, (_funds as IFundsGoal)?.Goal?.ForWhat);
        Log(_logger, $"Gold farming in {string.Join(", ", spot)} (monster level {MonsterLevel(spot[0])}): champions, uniques and chests only, the rest passed by.");
        var before = Gold();
        Hunt?.BeginRound();
        _mode.Set(true);
        try
        {
            // (Room in the bag for the finds: what stands in its way waits in the stash until the hunt is over. Each round, once in town: a hunt asked for on
            // Arreat Summit is in town only after its new game; run4274 20:00:41-20:01:06, 27 December 2026.)
            if (_player.Player().Area.IsTown())
                await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
            // (A trip home for life or mana begins the round again in the same game: from the first level it went through the emptied ones each
            // time, and what mana the character had was gone before the next. Tal Rasha's first tomb five times in ten minutes, the last two
            // hunts 0 gold and 182; run3997 12:05-12:15, 24 December 2026.)
            var left = spot.Where(a => Hunt?.IsEmpty(a) != true).ToList();
            if (left.Count < spot.Length)
                Log(_logger, $"Emptied in this game already: {string.Join(", ", spot.Except(left))}.");
            foreach (var area in left)
            {
                await _bus.InvokeAsync(new Navigation.TravelTo(area), cancellationToken).ConfigureAwait(false);
                await _bus.InvokeAsync(new Navigation.ExploreLevel(Enough), cancellationToken).ConfigureAwait(false);
                if (!Enough())
                    Hunt?.Empty(area);
                await _steps.MarkAsync("picking up what lies about", cancellationToken).ConfigureAwait(false);
                await _bus.InvokeAsync(new Interaction.PickUpNearby(30), cancellationToken).ConfigureAwait(false);
                // (What the character farms for is paid for: no further. Looked at after the round only, the character cleared two more levels of
                // the Sewers with 43,000 of the 26,230 wanted, and left the game on low life there.)
                if (Enough())
                    break;
            }

            _lastRound = _lastRound is { } round ? round with { Cleared = true } : null;

            using var town = Hunt?.Doing(HuntWork.Town);
            // Loot sold in town, and the monsters back with a new game.
            await _bus.InvokeAsync(new Navigation.TravelTo(_roles.Traveler.Town), cancellationToken).ConfigureAwait(false);
            await _bus.InvokeAsync(new VisitTown(TownVisitProfile.Full), cancellationToken).ConfigureAwait(false);
            // (While this game is worth keeping, on to a spot not emptied in it yet: with four of Diablo's seals open, Lord De Seis and the Infector of Souls dead, a new
            // game was begun because the Mausoleum and the Crypt were emptied before; run4042 00:22:16, 25 December 2026.)
            if (!Enough() && !(KeepsGame?.Invoke() == true && FullSpotLeft()))
            {
                await _roles.NewGames.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _mode.Set(false);
            if (Hunt is { } hunt)
            {
                if (_lastRound?.Cleared != true && hunt.BrokenOff() is { } kind)
                    Log(_logger, $"Driven out of the hunt by {kind} again: their champions and uniques are not gone after for gold for an hour, chests and the others are.");
                hunt.EndRound();
                Log(_logger, $"Gold hunt in {spot[0]}: {hunt.Summary(Gold() - before)}");
            }
        }
    }

    // True once their gold is what is farmed for.
    private bool Enough() => Enough(Gold());

    // (The purchase alone, when something waits that is lost with time, a boss is to be gone back to, or more would take a new game that loses what is done in this one; and then a
    // full belt is enough. The Jail emptied for 38,670 of 38,838 gold, and Baal's second wave, down to its cold mages, lost with a new game; run4301 03:20:51, 28 December 2026.)
    private bool Enough(int gold) => gold >= _funds.Target
        || _funds is IFundsGoal { Goal: { } goal } && (KeepsGame?.Invoke() == true) is var keeps
            && (gold >= goal.Needed && (Hurries?.Invoke() == true || BossWaits?.Invoke() == true || keeps && !FullSpotLeft())
                || keeps && !FullSpotLeft() && gold >= _options.StartBelow && Upkeep?.ToFill() is { } belt && gold >= belt);

    // Whether a spot is left that was not emptied in this game.
    private bool FullSpotLeft() => Hunt is { } hunt && SpotsBestFirst().Any(s => Full(s, hunt.IsEmpty));

    // Their gold, carried and stashed.
    private int Gold()
    {
        var inventory = _roles.Reader.ReadInventory();
        var gold = inventory.Gold + inventory.StashGold.Sum();
        if (gold == _held)
            return gold;
        _held = gold;
        // (The panel shows the title as it was last told: 13,034 all through a hunt that stood at 42,666; run4267 17:08:53, 27 December 2026.)
        if (_onRound)
            Events?.Publish(new Diagnostics.ActivityStarted(Title));
        return gold;
    }

    // Whether a round is under way: the panel shows the hunt's title then.
    private bool _onRound;

    private int MonsterLevel(AreaId area) =>
        _data.Levels.Find(area)?.MonsterLevelIn(_roles.Act.Act.Difficulty) ?? 0;

    // What a spot pays by the minute, next to the others: the packs with a leader in its levels, each worth more the higher
    // the monsters' level (the items' prices and the gold grow with it), for the time its levels take and one more for the
    // way there, the sale and the new game. (As the logs had it: the tombs 4,700 gold a minute, the Sewers 1,990, the Pit
    // 1,520; by this 184 for three tombs, 114 and 98.)
    private double Pays(AreaId[] spot) =>
        spot.Sum(a => (_data.Levels.Find(a)?.LeaderPacksIn(_roles.Act.Act.Difficulty) ?? 0) * MonsterLevel(a)) / (spot.Length + 1);

    // The guide's spot that pays the most among those the character can clear, at least two acts below the latest the character has reached
    // (easy there: no potions needed); the lowest when none is.
    private AreaId[] Spot()
    {
        var spots = SpotsBestFirst();
        return KeepsGame?.Invoke() == true && Hunt is { } hunt && spots.FirstOrDefault(s => Full(s, hunt.IsEmpty)) is { } full ? full : spots[0];
    }

    /// <summary>The spots besides the <paramref name="easy"/> ones whose monsters are of the character's <paramref name="level"/> at the most, the easiest first.</summary>
    internal static IEnumerable<AreaId[]> Harder(IEnumerable<AreaId[]> spots, IReadOnlyCollection<AreaId[]> easy, Func<AreaId, int> monsterLevel, int level) =>
        spots.Except(easy).Where(s => s.All(a => monsterLevel(a) <= level)).OrderBy(s => s.Max(monsterLevel)).ToList();

    /// <summary>Whether a level of <paramref name="spot"/> is not emptied in this game yet.</summary>
    internal static bool Full(AreaId[] spot, Func<AreaId, bool> isEmpty) => spot.Any(a => !isEmpty(a));

    // The spots the character can clear, the one that pays the most first; the lowest alone when none is.
    private List<AreaId[]> SpotsBestFirst()
    {
        var level = _player.Player().Level;
        var latest = Enum.GetValues<ActId>().Where(act => _waypoints.HasBeenInAct(act, _roles.Act.Act.Act)).DefaultIfEmpty(ActId.Act1).Max();
        var spots = _options.Spots[_roles.Act.Act.Difficulty]
            .Where(s => _data.Levels.Find(s[0])?.Act is { } act && (act <= latest - 2 || latest < ActId.Act3 && act == ActId.Act1))
            .OrderBy(s => MonsterLevel(s[0])).ToList();
        if (spots.Count == 0)
            spots = _options.Spots[_roles.Act.Act.Difficulty].OrderBy(s => MonsterLevel(s[0])).ToList();
        var easy = spots.Where(s => _options.IsEasy(_roles.Act.Act.Difficulty, MonsterLevel(s[0]), level) && _poorRounds.GetValueOrDefault((_roles.Act.Act.Difficulty, s[0])) < _options.PoorRounds)
            .OrderBy(Pays).Reverse().ToList();
        if (easy.Count == 0)
            easy = [spots[0]];
        // (While this game is worth keeping, the harder ones after them, the easiest first, up to the character's own level: at level 49 only the Mausoleum and the Crypt
        // were easy, and with both emptied a new game shut Diablo's seals; run4046 01:00:00, 25 December 2026.)
        // (The easy ones by their monsters' level then too, not by what they pay: driven out of one, that game may be lost, and with it more than gold; run4513 12:38:49, 30 December 2026.)
        return KeepsGame?.Invoke() == true ? [.. easy.OrderBy(s => s.Max(MonsterLevel)), .. Harder(spots, easy, MonsterLevel, level)] : easy;
    }

    // The round before judged once its loot is sold (the town visit before this round): one cut short that earned nothing
    // counts against its spot. (Run 2619 to 2622 went to Tal Rasha's Tombs 1,200 times, out within 30 s each time, where
    // the Pit had paid 20,000 a round.)
    private void CountLastRound()
    {
        var now = _player.Player().Level;
        if (_countedAt != now)
        {
            _poorRounds.Clear();
            (_countedAt, _lastRound) = (now, null);
        }

        if (_lastRound is not { } last)
            return;
        _lastRound = null;
        // (What was farmed for bought since: the gold at hand says nothing of the round. "Earned -23634 gold" with the mercenary's resurrection paid out of the Jail's 7,500;
        // run4435 14:17:00, 29 December 2026.)
        if (!last.Cleared && last.For != (_funds as IFundsGoal)?.Goal?.ForWhat)
            return;
        var earned = Gold() - last.Gold;
        if (last.Cleared || earned >= _options.EarnsAtLeast)
        {
            _poorRounds.Remove(last.Spot);
            return;
        }

        var poor = _poorRounds[last.Spot] = _poorRounds.GetValueOrDefault(last.Spot) + 1;
        Log(_logger, $"The round in {last.Spot.Area} was cut short and earned {earned} gold ({poor} in a row)"
            + $"{(poor >= _options.PoorRounds ? ": an easier spot until the character levels, in the difficulty below when this one has none" : "")}.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
