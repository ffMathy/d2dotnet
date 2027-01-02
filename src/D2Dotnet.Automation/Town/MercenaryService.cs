using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 39 of the architecture's migration: the SampleBot's mercenary (TownChores.cs: KindFor, IsKind, CheckMercenaryKind,
// HireMercenary with HiredSettled, ResurrectionCostAtMost, Hired, ListOpen, Hireling, Confirm and HireFirst,
// HireWithSaleGold, and GearMercenary with its slots and the refused sets), moved verbatim with its comments. The statics
// _refusedByMercenary and _refusedKinds are this service's state (one bot, one service: as long-lived as the statics); so
// is NoHireUntil, the HireMercenary task's at stage 37. What the town visits and the field
// keep of them (their kind, since when they stand beside them, Greiz's next entry, whether they are dead) is MercenaryState, the
// routine's TownVisitState (the same object, so both see the same). The visit's _mercenaryWantsGold stays the visit's
// (Activities.TownVisit's, one a visit): HireMercenary and HireWithSaleGold return it. The menu goes through the ShopService, the gold
// out of the stash through the GoldService, the keys through IGameInput (VirtualKeys.Down and Return; Up here), the waits
// are the game's clock with their old names and the times its TimeProvider (the system's in the bot, as DateTime.UtcNow
// was). What was still the bot's, ILegacyTownServices (the player, the town, the dialog's and panels' close, Failure,
// Proof) and ILegacyMercenary (travel, the acts reached, the difficulty, gold farming, the cursor's stow), is since stage 69
// (step 14) the TownServiceRoles, the Traveler, the WaypointRegistry, the act's map and the IGoldRequests (Farming's
// FundsRequests), the same calls in the same order. The log lines
// go through [LoggerMessage] in the same words. Stage 42: the kind is their class's profile's MercenaryPlan on the difficulty
// played (KindFor's table is Profiles.Generic's, the Fire Sorceress's plan the same Act 2 Defensive guard throughout).
// Stage 46: the hire is at the plan's town (MercenaryPlan.HireIn: Lut Gholein's Greiz for every build before, so the same
// for them; the Rogue Encampment's Kashya for the War Cry Barbarian's Act 1 Fire Rogue), and a Rogue's kind is read from
// the arrows they shoot (Fire Arrow or Cold Arrow), as a Rogue puts no aura on them.

/// <summary>
/// What the town visits and the field keep of the mercenary between visits: whether they are of the class's kind, since
/// when they stand beside them, the next entry of Greiz's list to hire, and whether they are dead.
/// </summary>
/// <remarks>
/// TownChores' statics <c>_rightKind</c>, <c>_besideSince</c>, <c>_nextEntry</c> and <c>MercenaryDead</c>, moved at
/// stage 37 into the routine's TownVisitState, and here at stage 39 (TownVisitState is one), so the L3 MercenaryService
/// keeps them. They lived as long as the process; one instance a bot keeps that.
/// </remarks>
public class MercenaryState
{
    /// <summary>Whether the mercenary is of the kind wanted, by their skills (null: not looked at yet since they were hired or brought back).</summary>
    public bool? RightMercenaryKind { get; set; }

    /// <summary>The next entry of Greiz's list to hire when the kind was wrong, and how many were tried (at most four).</summary>
    public int NextHireEntry { get; set; }

    /// <summary>
    /// Whether their mercenary is dead (null: not known yet), for the rows of a hireling's menu (Resurrect above Hire):
    /// set when they die, when one is seen alive, when a resurrection fails or succeeds, and when the hireling's list
    /// opens on the Resurrect row's place (none dead).
    /// </summary>
    public bool? MercenaryDead { get; set; }

    /// <summary>When they died in the field (null: not seen).</summary>
    public DateTime? MercenaryDiedAt { get; set; }

    /// <summary>The act they died in (null: not seen).</summary>
    internal ActId? DiedIn { get; set; }

    /// <summary>Since when they are seen alive, for one who was so before the bot started (null: not seen alive).</summary>
    internal DateTime? AliveSince { get; set; }

    /// <summary>
    /// Whether, with them dead, the character has had to leave a monster that none of their skills hurt: they are worth bringing back however
    /// short their last life was, a dear one with the potions paid for as well unless a boss needs them or that monster holds the only way on. Cleared once they are back.
    /// </summary>
    public bool NeededAgainstImmunes { get; set; }

    // Whether what none of their skills hurt holds the only way on, or came into the way again and again: brought back at any price the gold covers. Cleared once they are back, and with the game.
    internal bool HoldsTheWay { get; set; }

    /// <summary>
    /// Whether, with them dead, what is left of a boss fight is only for them to hurt: their gold is farmed before the character goes back to it. Not so for just any
    /// monster the character had to leave (<see cref="NeededAgainstImmunes"/>). Cleared once they are back.
    /// </summary>
    // (A monster in the field that no skill of theirs hurt, and the High Council, every one of whom Ysmira could hurt and the way to them clear, was left for the
    // Jail's gold and a new game; run4221 05:23:48-05:24:29, 27 December 2026.)
    public bool BossNeedsThem { get; set; }

    /// <summary>
    /// Whether, with them dead, a boss is next: they are worth bringing back however short their last life was, when their price is
    /// paid for. Cleared once they are back.
    /// </summary>
    public bool NeededForBoss { get; set; }

    // Whether the character was driven out of a quest with them dead: brought back for the next try, once their price and the town's upkeep are there, however
    // short their last life was. (The Durance of Hate walked into alone with 45,083 and 49,819 gold and their 13,860, "they lived less than 10 minutes the last
    // time": run4082 11:07:08 and 11:10:22, 25 December 2026.) Cleared once they are back.
    internal bool MissedOnTheWay => TriesMissed > 0;

    /// <summary>How many tries in a row at one quest drove the character out with them dead. Cleared once they are back.</summary>
    internal int TriesMissed { get; set; }

    private QuestId? _missedOn;

    /// <summary>A try at a quest drove the character out with them dead: another quest's tries begin the count again.</summary>
    /// <param name="quest">The quest.</param>
    internal void Missed(QuestId quest)
    {
        TriesMissed = _missedOn == quest ? TriesMissed + 1 : 1;
        _missedOn = quest;
    }

    /// <summary>
    /// Whether a boss is still ahead that nothing but the mercenary hurts: until it is next (<see cref="NeededAgainstImmunes"/>) a dead one is brought back for
    /// another fight only when the gold covers their price twice. Forgotten with the game.
    /// </summary>
    public bool KeptForImmune { get; set; }

    // Whether a boss only they can hurt is about to be begun, nothing of it done yet: once they are bought, the price of the next resurrection is gold to farm first. (Bought with
    // the last of the gold, dead half a minute into the fight, and the Grand Vizier's life back by the time the next was paid for: run4060 04:53:04-05:02:39, 25 December 2026.)
    internal bool NextPricedToo { get; set; }

    /// <summary>Their level when they were last seen alive (0: never seen); their resurrection costs by it.</summary>
    public int LastLevel { get; set; }
}

/// <summary>
/// The mercenary: which kind a class takes, hired or brought back in town, judged by their aura in the field, and geared
/// with what the character carries that they would do better with.
/// </summary>
public sealed partial class MercenaryService : IGameLifecycleHandler, IMercenaryKindCheck
{
    private const int VkUp = 0x26;

    // The mercenary's panel (hirelinginventorypanelhd.json, a left panel): its slots for the head, the torso, the weapon
    // hand and the shield hand.
    private static readonly FrozenDictionary<GearSlot, (int X, int Y, int Width, int Height)> MercenarySlotRects = new Dictionary<GearSlot, (int X, int Y, int Width, int Height)>()
    {
        [GearSlot.Head] = (481, 193, 196, 196), [GearSlot.Torso] = (481, 433, 196, 294),
        [GearSlot.Weapon] = (108, 336, 196, 392), [GearSlot.Shield] = (861, 336, 196, 392),
    }.ToFrozenDictionary();

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly ShopService _shops;
    private readonly GoldService _gold;
    private readonly InventoryPanel _inventory;
    private readonly GearEvaluator _rules;
    private readonly TownServiceRoles _roles;
    private readonly Lazy<ITraveler> _traveler;
    private readonly IWaypointRegistry _waypoints;
    private readonly IGoldRequests _funds;
    private readonly ILogger _logger;
    private readonly ICharacterProfileProvider _profiles;

    // Items the mercenary would not wear (its affixes ask a higher level than the base item's), and the kinds of them at
    // their level: not offered again, nor bought for them. The items by their unit id, which is the game's: game-scoped,
    // forgotten with each new game (a unit id of the old game is another item in the new one, which was never offered
    // to them; behaviour commit of stage 39). The kinds at their level hold across games and stay.
    private readonly HashSet<UnitId> _refusedByMercenary = [];
    private readonly HashSet<(ItemId, int)> _refusedKinds = [];

    /// <summary>The mercenary's service.</summary>
    /// <param name="reader">The monsters, the inventory, the menus.</param>
    /// <param name="clock">The waits and the time.</param>
    /// <param name="input">The keys of the hireling's list and the mercenary's screen.</param>
    /// <param name="keys">The key bindings (the mercenary's screen).</param>
    /// <param name="shops">The hireling's menu and the purse.</param>
    /// <param name="gold">The gold taken out of the stash for a hire.</param>
    /// <param name="inventory">The inventory panel.</param>
    /// <param name="rules">What an item is worth to them.</param>
    /// <param name="state">What the visits and the field keep of them (the routine's TownVisitState).</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="traveler">The travel to the hireling's town and back (made late: the travel's legs talk to NPCs and fight on the way).</param>
    /// <param name="waypoints">The acts the character has been in (their towns reached), in this difficulty.</param>
    /// <param name="funds">Gold farming asked for, when the hire or the resurrection cannot be paid.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their class's profile, whose mercenary plan names their kind (the built-in ones when null).</param>
    public MercenaryService(GameReader reader, IGameClock clock, IGameInput input, Func<KeyBindings> keys, ShopService shops, GoldService gold,
        InventoryPanel inventory, GearEvaluator rules, MercenaryState state, TownServiceRoles roles, Lazy<ITraveler> traveler,
        IWaypointRegistry waypoints, IGoldRequests funds,
        ILogger<MercenaryService>? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(funds);
        (_reader, _clock, _input, _keys, _shops, _gold, _inventory, _rules, State, _roles) =
            (reader, clock, input, keys, shops, gold, inventory, rules, state, roles);
        (_traveler, _waypoints, _funds) = (traveler, waypoints, funds);
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _gameSince = UtcNow;
    }

    /// <summary>What the visits and the field keep of them.</summary>
    public MercenaryState State { get; }

    /// <summary>No hire tried before this (after one failed).</summary>
    public DateTime NoHireUntil { get; set; } = DateTime.MinValue;

    /// <summary>Whether they were dead when the bot last ran; null: not remembered.</summary>
    public MercenaryDeathRecord? Deaths { get; init; }

    private DateTime UtcNow => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>True when the mercenary refused an item of the kind at their level: none bought for them.</summary>
    public bool IsRefusedKind(ItemId item, int level) => _refusedKinds.Contains((item, level));

    /// <summary>True when the mercenary refused the item: not offered to them again (this game).</summary>
    public bool Refused(UnitId item) => _refusedByMercenary.Contains(item);

    /// <summary>The items refused by their unit id forgotten (a new game: its unit ids are other items).</summary>
    public void ForgetGame()
    {
        _refusedByMercenary.Clear();
        (State.KeptForImmune, State.NextPricedToo, State.HoldsTheWay) = (false, false, false);
        // (A monster nothing of theirs hurts stays with its game; a boss only the mercenary can hurt is there in the next one too.)
        State.NeededAgainstImmunes &= State.BossNeedsThem;
        (_enteredAt, _noneFollows, _seenThisGame) = (UtcNow, false, false);
    }

    // When the character came into this game, and whether none was seen following them once the game had time to show them: in the
    // same game they come only by a hire or a resurrection, so they are not waited for again. (Run3608, 19 December 2026: the
    // Warlock, who never hired one, stood 5 s at each visit, two in one game, for one who was never there.)
    private DateTime _enteredAt = DateTime.MinValue;
    private bool _noneFollows, _seenThisGame;

    // ---- The game scope (stage 39's behaviour commit) ----

    /// <inheritdoc />
    /// <remarks>First of all (0), with the portal: what belongs to the old game is forgotten before anything else.</remarks>
    public int Order => 0;

    /// <inheritdoc />
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc />
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        ForgetGame();
        _gameSince = UtcNow;
        return default;
    }

    // ---- The kind ----

    // The guides (icy-veins fireball sorceress, gameslikefinder's mercenary guide, maxroll; read 2026-11-30): the Act 2
    // mercenary for nearly every build; Holy Freeze (Defensive, Nightmare) the safe choice for a caster who stays back,
    // Might (Offensive) for those who fight up close. (Stage 42 of the architecture's migration: the profile's MercenaryPlan holds
    // it, Profiles.Generic the old class table: a Sorceress or a Necromancer the Defensive guard, the others the Offensive.)
    /// <summary>The kind of mercenary their class's profile takes on <paramref name="difficulty"/>.</summary>
    public MercenaryKind KindFor(CharacterClass characterClass, Difficulty difficulty) => _profiles.For(characterClass).Mercenary.For(difficulty);

    /// <summary>The hireling's class of <paramref name="kind"/>: a Rogue for Act 1's, a Desert Guard for Act 2's.</summary>
    public static MonsterId? HirelingOf(MercenaryKind kind) => kind switch
    {
        MercenaryKind.Act1Fire => MonsterId.Rogue2,
        MercenaryKind.Act2Defensive or MercenaryKind.Act2Offensive => MonsterId.Guard,
        _ => null,
    };

    /// <summary>
    /// Whether a mercenary with <paramref name="skills"/> (<see cref="GameReader.ReadSkillsOf"/>) is of <paramref name="kind"/> on
    /// <paramref name="difficulty"/>: they have its aura, or its arrows. Null: no skills read of them yet.
    /// </summary>
    // (By the auras on the character before, out of town: Aldren still carried the Defiance of their first guard after that one was
    // gone, and two guards with Blessed Aim after it, 455 and 507 gold, were judged Defiance ones; run3949 20:36:00, 23 December 2026.
    // A Rogue was judged by the arrows that flew beside them.)
    public static bool? IsKind(IReadOnlyDictionary<SkillId, SkillPoints> skills, MercenaryKind kind, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(skills);
        return IsKind([.. skills.Keys], kind, difficulty);
    }

    private static bool? IsKind(IReadOnlyCollection<SkillId> skills, MercenaryKind kind, Difficulty difficulty)
    {
        var guides = HireList.SellsTheGuidesAuras(difficulty);
        var theirs = kind switch
        {
            MercenaryKind.Act1Fire => SkillId.FireArrow,
            MercenaryKind.Act2Defensive => guides ? SkillId.HolyFreeze : SkillId.Defiance,
            _ => guides ? SkillId.Might : SkillId.BlessedAim,
        };
        return skills.Count == 0 ? null : skills.Contains(theirs);
    }

    /// <summary>
    /// Whether the mercenary is of the class's kind, read from their own skills, in town too, and kept until the next hire (the town
    /// visit swaps a wrong one). Cheap; called often.
    /// </summary>
    public void CheckMercenaryKind()
    {
        if (State.RightMercenaryKind is not null)
        {
            // (Known: only their level kept, for their price should they die.)
            if (UtcNow - _levelReadAt >= TimeSpan.FromSeconds(10))
            {
                _levelReadAt = UtcNow;
                Hired();
            }

            return;
        }

        if (!Hired() || Living() is not { } them)
            return;
        var kind = KindFor(_roles.Player.Player().Class, _roles.Act.Act.Difficulty);
        var skills = _reader.ReadSkillsOf(them.Id);
        // Another act's hireling is not of the kind, whatever their skills: by their class (monstats' hireling rows).
        if ((HirelingOf(kind) is { } hireling && them.Class != hireling ? false : IsKind(skills, kind, _roles.Act.Act.Difficulty)) is not { } right)
            return;
        (State.RightMercenaryKind, _newlyHired) = (right, false);
        Log(_logger, right
            ? $"The mercenary is {kind} (a {them.Class} with {string.Join(", ", skills.Keys)})."
            : $"The mercenary is not {kind} (a {them.Class} with {string.Join(", ", skills.Keys)}): swapped at a town visit with {SwapGold():N0} gold, their gear taken off first.");
    }

    // The mercenary who follows them, the nearest first (one left behind by a swap is in the game's memory a while longer).
    private Monster? Living() => _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);

    // ---- The hire ----

    /// <summary>Whether a mercenary of level <paramref name="mercenary"/> (0: not known) is too far below the character: under two thirds of their level.</summary>
    internal static bool IsOutgrown(int mercenary, int character) => mercenary > 0 && mercenary * 3 < character * 2;

    // The character's level when an outgrown one was last swapped (0: never): not again before they have outgrown that level too.
    private int _outgrownAt;

    /// <summary>Whether their mercenary, known to be dead, waits for more gold than the character has.</summary>
    public bool WaitsForGold() => KnownDead() && WorthBringingBack(_shops.Purse()) && WaitsForGold(Hired(), true, _shops.Purse(), GoldForThem());

    /// <summary>
    /// Whether a mercenary known to be dead waits for the gold: less of it (<paramref name="gold"/>, carried and stashed)
    /// than <paramref name="atMost"/>, the most their resurrection can cost.
    /// </summary>
    public static bool WaitsForGold(bool hired, bool dead, int gold, int atMost) => !hired && dead && gold < atMost;

    private enum Revival
    {
        Back,
        NoneDead,
        Failed,
    }

    // A dead one brought back, its gear with it, by the first of the menu's rows that does it. They are paid from what the character
    // carries and the stash's personal tab, as the shops are: gold is fetched first only from the shared pages; when it
    // fails all the same with less carried than it can cost, all of it is taken out and they are asked once more.
    private async Task<Revival> ResurrectAsync(GameUi ui, MonsterId reviver, int[] rows, CancellationToken cancellationToken)
    {
        await _roles.Bus.InvokeAsync(new BringGoldWithinReach(ResurrectionCostAtMost()), cancellationToken).ConfigureAwait(false);
        // (They were there all along, only read late: in a game just entered.)
        if (Hired())
        {
            State.MercenaryDead = false;
            return Revival.Back;
        }

        var why = WhyWorthTheirPrice(_shops.Purse()) ?? "asked for";
        for (var withAllGold = false; ; withAllGold = true)
        {
            foreach (var row in rows)
            {
                var before = GoldService.WithinReach(_reader.ReadInventory());
                await _shops.ChooseOptionByKeysAsync(reviver, () => Hired() || ListOpen(), settle: 2, option: row, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (Hired())
                {
                    // (The gold goes down a moment after they stand there: run2613 logged "for 0 gold", the panel
                    // showing 30,279 then 7,599 gold, 22,680 paid. Waited for, a second at most, for the log.)
                    // (And the stash's part after the carried one's: "for 10406 gold" of 19,500 paid, run4053 02:38:11, 25 December 2026. Till it stays.)
                    var last = before;
                    await WaitAsync(() => GoldService.WithinReach(_reader.ReadInventory()) is var now && now != before && now == Interlocked.Exchange(ref last, now),
                        1, cancellationToken).ConfigureAwait(false);
                    var paid = before - GoldService.WithinReach(_reader.ReadInventory());
                    State.RightMercenaryKind = null;
                    (State.MercenaryDead, State.MercenaryDiedAt) = (false, null);
                    Deaths?.BroughtBack(_roles.Player.Player().Name, _roles.Act.Act.Difficulty, UtcNow);
                    Log(_logger, $"Resurrected the mercenary at {reviver}, with its gear, for {ResurrectionCostAtMost()} gold at most, {paid} of it gone from what the character carries and the stash so far (the menu's row {row + 1}): {why}.");
                    _lastTripForBoss = UtcNow;
                    _roles.Proof.Proof("resurrected the mercenary");
                    MercenaryBought();
                    return Revival.Back;
                }

                // (The menu's second option is Resurrect when one is dead, else Hire, which opens the list: none dead.)
                var noneDead = ListOpen();
                await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                if (noneDead)
                    return Revival.NoneDead;
            }

            var purse = _reader.ReadInventory();
            // (Nor again with no more than they were asked with: they are paid from the personal tab too.)
            if (withAllGold || purse.Gold >= ResurrectionCostAtMost() || purse.Gold + purse.StashGold.Sum() <= GoldService.WithinReach(purse))
                return Revival.Failed;
            Log(_logger, $"{reviver} did not bring the mercenary back with {purse.Gold:N0} gold carried: once more with the stash's.");
            await _roles.Bus.InvokeAsync(new WithdrawGold(), cancellationToken).ConfigureAwait(false);
        }
    }

    // What gold is asked for.
    private const string ForHire = "a mercenary", ForResurrection = "the mercenary's resurrection";

    // They are there: no gold farmed for them any more.
    private void MercenaryBought()
    {
        _funds.Bought(ForResurrection);
        _funds.Bought(ForHire);
        if (State.NextPricedToo && _shops.Purse() < ResurrectionCostAtMost() + UpkeepKept())
            _funds.Request(ResurrectionCostAtMost() + UpkeepKept(), "the mercenary's next resurrection");
        State.NextPricedToo = false;
    }

    // Hired, looked at until 5 s into the game (true as soon as they are seen): a living one is not read at once in a new game.
    private async Task<bool> HiredSettledAsync(CancellationToken cancellationToken = default)
    {
        // (Known dead: nobody to wait for. It was 5 s standing at every visit of the farming for their own gold.)
        // (One seen in this game may be a moment behind them after a portal or a waypoint: waited for in full.)
        var left = State.MercenaryDead == true || _noneFollows ? TimeSpan.Zero : _seenThisGame ? ShowsWithin : _enteredAt + ShowsWithin - UtcNow;
        var asked = UtcNow;
        if (!await _clock.UntilAsync(Hired, left < TimeSpan.Zero ? TimeSpan.Zero : left, "TownChores.HiredSettled", cancellationToken).ConfigureAwait(false))
        {
            _noneFollows = true;
            return false;
        }

        // (How long a living one takes to show is the measure of ShowsWithin: one died unseen in the Jail and the town waited
        // the 5 s in full, run3666 21:39:19-24, 19 December 2026.)
        if (UtcNow - asked is { TotalMilliseconds: > 100 } late)
            Log(_logger, $"The mercenary showed {late.TotalMilliseconds:F0} ms after they were looked for ({(UtcNow - _enteredAt).TotalMilliseconds:F0} ms into the game).");

        (State.MercenaryDead, _noneFollows, _seenThisGame) = (false, false, true);
        return true;
    }

    // How long into a game a mercenary who follows them may still not be read. (A cap: the game tells nothing of one coming.)
    private static readonly TimeSpan ShowsWithin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The most resurrecting the mercenary can cost: the game's min(int(level * level / 2) * 15, 50,000) at their level,
    /// which is never above theirs (9,180 at 35, 9,720 at 36, 10,830 at 38, 22,680 at 55: the logs and Kashya's menu).
    /// </summary>
    // The last price paid, the measure before, was learnt only once one was paid, and from the carried gold, which the
    // game spares by drawing on the stash ("for 0 gold"): the farm stopped at 12,000 and the visit failed on "You do not
    // have enough gold for that" with 10,254 against 22,680 (run2107 and run2254, Kashya).
    public int ResurrectionCostAtMost()
    {
        // Their level when last seen, one more for what they may have gained since; theirs (the most they reach) when never seen.
        // (By theirs, 17, their price was taken for 2,160 and gold farming chosen for it; Greiz brought their level-3 Rogue back for
        // 90, run3749 23:50:36-23:51:14, 20 December 2026.)
        // (Dead, the save tells their level, which grows no more: a bot started since took its own 79 for it, 46,800 gold for the 43,320 of a level 76, and Osmund went back to Baal's throne without
        // them with 46,791; run4621 19:54:52, 1 January 2027.)
        var character = _roles.Player.Player().Level;
        var level = Saved() is { IsDead: true } saved && (_hirelings ??= new Hirelings(_reader.Database)).Of(saved) is { } them ? Math.Clamp(them.Level, State.LastLevel, Math.Max(character, State.LastLevel))
            : State.LastLevel > 0 ? Math.Min(character, State.LastLevel + 1) : character;
        // (The game's own numbers, from hireling.txt; the hand-typed ones only when the table is not there.)
        return (_hirelings ??= new Hirelings(_reader.Database)).ResurrectionCostAtMost(level) ?? ResurrectionCostAtMost(level);
    }

    private Hirelings? _hirelings;

    /// <summary>The most resurrecting the mercenary can cost with them at <paramref name="level"/>, by the numbers of the game's hireling.txt (15, 2 and 50,000).</summary>
    /// <remarks>Without the game's tables; the instance's <see cref="ResurrectionCostAtMost()"/> reads them (<see cref="Hirelings.ResurrectionCostAtMost"/>).</remarks>
    public static int ResurrectionCostAtMost(int level) => Math.Min(level * level / 2 * 15, 50_000);

    /// <summary>Whether a runeword better than what they wear lies ready for them: a short life without it is not held against them; null: never.</summary>
    public Func<bool>? RunewordWaits { get; set; }

    /// <summary>Whether a trip to town now would undo the boss fight under way (the Ancients, whole again once the summit is left): no trip for them then; null: never.</summary>
    public Func<bool>? FightLostByLeaving { get; init; }

    /// <summary>The gold kept for something better than them (the base of their own weapon); null: none.</summary>
    public Func<int>? GoldKept { get; init; }

    // What they cost at most, with what is kept for their own weapon: a few thousand for a runeword's base come before their 30,000.
    // (Not when a boss waits for them (State.NeededForBoss): with 6,752 gold and their 3,000, the 13,377 kept for their weapon sent
    // a Barbarian gold farming for 16,377 before Kurast, run3698 03:07:36, 20 December 2026.)
    // With the upkeep always (repairs and a belt of potions): paid for them without it, the character is farmed for it at once.
    private int GoldForThem() => ResurrectionCostAtMost() + (_allForThem ? 0 : UpkeepKept()) + KeptForGear();

    /// <summary>
    /// Whether they are dead and the gold for them comes before a quest broken off for town is gone back to: only they can hurt what is left of a boss, or the way to
    /// the boss was not won without them in three tries.
    /// </summary>
    // (Asked for after the third way lost, and back to the Worldstone Keep alone 18 s later, the quest broken off there waiting: twice more out of it within a minute;
    // run4627 21:14:48-21:15:32, 1 January 2027.)
    public bool ComesBeforeTheQuest => State.MercenaryDead == true && (State.BossNeedsThem || ForTwo() is not null);

    // What two lives of theirs take, with a boss ahead and its way not won alone (null: not so, or they fell at once here the last time).
    // (Seven tries at the Worldstone Keep alone in seven minutes, the gold from 24,280 down to 12,182 by the potions; run4625 20:47:01-20:54:02, 1 January 2027. The Jail of Hell gave Osmund
    // 66,113 gold in 5 minutes and 89,372 in 11 that day, runs 4615 and 4618: a life is paid for in a few minutes there, not in the hour and a half of Nightmare's tombs.)
    private int? ForTwo() => State.TriesMissed >= NotWonAlone && DiesOnTheWay() && !NoHelpHere(LastLife()) ? 2 * ResurrectionCostAtMost() + UpkeepKept() : null;

    // (Nor when none of the character's skills hurts what is in the way: with De Seis's seal open and 27,518 gold, 6,642 of it kept for a shield, the
    // character went farming for their 15,870; run4028 21:52:27, 24 December 2026.)
    // (Only for gear that costs less than they do: a mercenary of 2,430 gold waited for a dearer base with 10,665 there, and the
    // character left the Chaos Sanctuary to farm the Catacombs for 13 minutes, run3870 19:54:24-20:08:12, 22 December 2026.)
    private int KeptForGear() => State.NeededForBoss || State.NeededAgainstImmunes ? 0 : KeptForGear(GoldKept?.Invoke() ?? 0, ResurrectionCostAtMost());

    /// <summary>What is kept for the character's own gear before the mercenary is brought back: the gear's price, when it is the cheaper of the two.</summary>
    /// <param name="gear">What the gear costs.</param>
    /// <param name="mercenary">What bringing the mercenary back costs.</param>
    internal static int KeptForGear(int gear, int mercenary) => gear < mercenary ? gear : 0;

    /// <summary>The gold a town visit needs (repairs and a belt of potions), kept back from them even before a boss; null: none.</summary>
    public Func<int>? Upkeep { get; init; }

    private int UpkeepKept() => Upkeep?.Invoke() ?? 0;

    // Their price and what the potions take: a dear one's with the visit under way and the next, a cheap one's with one.
    internal static int WithPotionsPaid(int price, int visit) => price + (price > EarnedInALife ? 2 : 1) * visit;

    // (Nightmare, level 64, 2026-12-14: 30,720 gold for a life of 15, 52, 15 and then 2 minutes, where the character earned some 3,000
    // a minute: ten minutes pay for them. At 12:23 the two minutes left their 27,000, too little for their own weapon.)
    private static readonly TimeSpan WorthALife = TimeSpan.FromMinutes(10), ForgottenAfter = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether a dead mercenary is worth their price with this much gold: yes, but after a life of under ten minutes only when
    /// as much again (and what is kept for their weapon) stays with them; an hour after that death they are tried again.
    /// </summary>
    /// <param name="gold">Their gold, carried and stashed.</param>
    // (Their need first: with them dead after a life of under ten minutes, Baal's waves in Nightmare had Doom Knights immune to
    // their fire stand on them until the character left the game, round after round, their experience a minute down from 307,000 to 120,000,
    // run2875 to run2877, 16 December 2026.)
    // (Brought back for Lord De Seis, whom the character's own spells kill, for 10,406 gold, and dead among the Doom Knights 6 s into that fight; the Grand
    // Vizier of Chaos, whom only they can hurt, was still to come; run4053 02:38:11-02:38:44, 25 December 2026.)
    public bool WorthBringingBack(int gold) =>
        !(State.KeptForImmune && !State.NeededAgainstImmunes && gold < 2 * ResurrectionCostAtMost()) && WorthTheirPrice(gold);

    private bool WorthTheirPrice(int gold) => WhyWorthTheirPrice(gold) is not null;

    // Why a dead one is brought back with this much gold, for the log; null: they stay dead. (Four resurrections at 36,750 gold in seven minutes, each life under
    // three, down to 11,032 gold and off to farm for potions, and no line of the log said which of these paid: run4447 17:52:16-17:59:19, 29 December 2026.)
    private string? WhyWorthTheirPrice(int gold)
    {
        var life = LastLife();
        // (One ordinary Horadrim Ancient among 21 monsters left behind on the way through the Worldstone Keep: 42,045 of some 56,000 gold paid, for a life of 2 min 39 s;
        // run4615 17:20:01-17:23:02, 1 January 2027.)
        if (State.NeededAgainstImmunes && (State.BossNeedsThem || State.HoldsTheWay || gold >= WithPotionsPaid(ResurrectionCostAtMost(), UpkeepKept())))
            return "needed against what nothing else hurts";
        if (State.NeededForBoss && !NoHelpHere(life))
            return "a boss is next";
        // (One of the wrong kind, dead, with the gold for the swap after: brought back, so that their gear comes off for the
        // next one, not lost with them. Sereth's Defiance guard died at 06:44 with a Bardiche, a Blood Helm and a set Chain
        // Mail, and stayed dead with 14,470 gold: "they lived less than 10 minutes"; run3766, 21 December 2026. One of no known
        // kind too, in gear, with that gold: brought back, their kind is seen.)
        if ((KnownKind() == false || KnownKind() is null && _reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Mercenary))
            && gold >= ResurrectionCostAtMost() + SwapGold())
            return KnownKind() == false ? "of the wrong kind, their gear wanted for the next" : "in gear, their kind not seen yet";
        // (With the gold for two of them there, 99,029, one more was bought for the walk, and a gold hunt of eight minutes gone with it: run4471 23:26:01, 29 December 2026.)
        // (But one life goes to a way that is not won alone, the other kept for the boss: 47 of 55 ways into the Worldstone Keep's second level ended in a flight without them, most within
        // seconds of the waypoint, the last of them with 99,000 to 110,000 gold in the stash; run4560 to run4624 20:32:03, 1 January 2027.)
        if (DiesOnTheWay())
            return BackAmongAPack() ? null : gold >= SmallChange * ResurrectionCostAtMost() + UpkeepKept() ? "their price is small change"
                : State.TriesMissed >= NotWonAlone && gold >= 2 * ResurrectionCostAtMost() && !NoHelpHere(life) ? $"missed on {State.TriesMissed} tries that drove the character out, and there is gold for two of them" : null;
        // (Nor is a dear one bought blind with the gold the potions need, their last life not seen as the bot started since: 42,180 of 50,000 gold twice in a quarter of
        // an hour, for lives of 98 and 146 seconds by the Hellforge, and the potions farmed for; run4475 00:43:36 and run4477 00:59:51, 30 December 2026.)
        if (life is not { Died: { } died } last)
            return State.BossNeedsThem || ResurrectionCostAtMost() <= EarnedInALife || gold >= ResurrectionCostAtMost() + GoldForThem() ? "no death of theirs known" : null;
        if (died - last.Back >= WorthALife)
            return $"their last life was {(died - last.Back).TotalMinutes:0} minutes";
        if (UtcNow - died >= ForgottenAfter)
            return "their last death is an hour ago";
        // (A short life with nothing in their hands says nothing of the next one: they are given a weapon in the same visit, GearShopper.
        // Ysmira's stayed dead twice for it, run3983 08:34:31 and 08:37:31, 24 December 2026.)
        // (With what this visit buys as well as what the next one needs, no more asked where they are cheap: 41,070 gold paid with some 52,000 there, the belt filled from the rest, and the 8,225 left
        // were under a visit's 9,000: off to the Jail for gold from the Worldstone Keep nine seconds later; run4613 16:39:41-16:39:48, 1 January 2027.)
        if (State.MissedOnTheWay && gold >= WithPotionsPaid(ResurrectionCostAtMost(), UpkeepKept()) && !NoHelpHere(life))
            return "missed on a try that drove the character out";
        if (DiedUnarmed() && gold >= ResurrectionCostAtMost() + ForPotions)
            return "they died without a weapon";
        // (Nor does one in worse armour: Thornwyn's lived four minutes among the Flayers of Hell, their Smoke was made then, 50 to every resistance, and they stayed dead
        // with 100,919 gold and up to 37,800 of it their price; run4345 12:51:03-12:51:50, 28 December 2026.)
        if (gold >= GoldForThem() && RunewordWaits?.Invoke() == true)
            return "a runeword lies ready for them";
        return gold >= ResurrectionCostAtMost() + GoldForThem() && !(NoHelpHere(life) && UtcNow - died < WorthALife) ? "the gold for another after this one is there" : null;
    }

    // Their last life, its end noted when they are known to be dead. One who was alive as the bot started has lived since they were first seen so: a life of
    // no known beginning was none at all, and its end no reason to look at the price. (Brought back by the run before, dead 2 minutes into this one, and 35,475 gold paid for
    // the next life of 33 seconds: "no death of theirs known"; run4450 18:20:30-18:22:15, 29 December 2026.)
    private (DateTime Back, DateTime? Died)? LastLife()
    {
        if (Deaths is not { } deaths)
            return null;
        var (character, difficulty) = (_roles.Player.Player().Name, _roles.Act.Act.Difficulty);
        if (deaths.LastLife(character, difficulty) is null && State.AliveSince is { } since)
            deaths.BroughtBack(character, difficulty, since);
        if (KnownDead())
            deaths.Died(character, difficulty, State.MercenaryDiedAt ?? UtcNow);
        return deaths.LastLife(character, difficulty);
    }

    // Whether the dead one's gear is there to see, and no weapon in it.
    private bool DiedUnarmed()
    {
        var worn = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        return worn.Count > 0 && !worn.Exists(i => i.Info?.Kind == Data.ItemKind.Weapon);
    }

    /// <summary>Whether a mercenary's last life ended within <see cref="TooShortALife"/> of being brought back: no help at the boss that took it.</summary>
    /// <param name="life">When they were brought back, and when they died.</param>
    // (Osmund's paid 1,260 gold at each of two visits home from Duriel and died within a second of coming out of the portal, 41 s and 26 s after
    // they were brought back; run3908 10:29:57-10:31:28, 23 December 2026. Not with gold to spare either, for ten minutes.)
    internal static bool DiedAtOnce((DateTime Back, DateTime? Died)? life) => life is { Died: { } died } last && died - last.Back < TooShortALife;

    // (What took them at once is behind the character in another act: Osmund's fell to Mephisto at 13:55:11, and with Mephisto dead at 13:55:14
    // and 62,969 gold, 1,920 for them was refused at the Pandemonium Fortress; run3920 13:55:39, 23 December 2026.)
    // (In a new game the whole way to the boss is before them again, not its blows as they come out of the portal: Aldren crossed the Chaos
    // Sanctuary and met Diablo alone with 38,844 gold, "they lived less than 10 minutes the last time"; run3969 00:47:00, 24 December 2026. With
    // the mercenary a round took 30 % of Diablo's life, without them next to none.)
    private bool NoHelpHere((DateTime Back, DateTime? Died)? life) =>
        DiedAtOnce(life) && !(life?.Died < _gameSince) && (State.DiedIn is not { } act || act == _roles.Player.Player().Area.GetAct());

    // Whether they fell at once in this act, in this game or the one before, and nothing waits that only they can hurt.
    // (In no act known: seen by the run before. An hour after it they are tried again, as with the gold there.)
    // (Nothing of a boss, that is: one of the High Council hopped past on the way to Mephisto, whom the character hurts, was enough to ask for 63,240 gold; run4238
    // 09:03:40, 27 December 2026.)
    private bool FellAtOnceHere() => !State.BossNeedsThem && (State.DiedIn is not { } act || act == _roles.Player.Player().Area.GetAct())
        && LastLife() is { Died: { } died } life && UtcNow - died < ForgottenAfter && DiedAtOnce(life);

    // Whether their last life, in this act, was over before the farming for it had been earned back, and their price is more than that long a farming earns: brought
    // back with the gold there, never farmed for. (However long ago: an hour after a life of some minutes among the Ancients of Hell their 43,320 gold were farmed for,
    // three times what was missing, 85 minutes at the 1,000 a minute Nightmare's tombs gave net; run4261 14:56:42, 27 December 2026.)
    // (Nor for one monster of the field nothing else hurts, as FellAtOnceHere: 54,180 gold and as much twice over were gone hunting for in the Jail, two games after such a one
    // was left by the Hellforge; run4479 01:33:25, 30 December 2026.)
    private bool NotWorthFarming() => !State.BossNeedsThem && ResurrectionCostAtMost() > EarnedInALife
        && (State.DiedIn is not { } act || act == _roles.Player.Player().Area.GetAct())
        && LivedShortOrUnseen(LastLife());

    // (One whose life was not seen, the bot started since: no life that paid is known, and a dear price is no bet to farm for. Brought back for 40,000 gold and dead three minutes
    // later in the Durance of Hate, the bot started anew, and 107,769 gold were farmed for the next life with Mephisto to be gone to; run4364 17:39:54, 28 December 2026.)
    private static bool LivedShortOrUnseen((DateTime Back, DateTime? Died)? last) => last is not { } life || (life.Died is { } died && died - life.Back < WorthALife);

    /// <summary>
    /// Whether they are dead, dear, and no life of theirs is known that paid their price: nothing is hunted for them until they are cheap or one lives longer.
    /// </summary>
    public bool StaysDeadForNow() => KnownDead() && ResurrectionCostAtMost() > EarnedInALife && LivedShortOrUnseen(LastLife());

    // What farming earns in WorthALife, the potions drunk for it paid: some 1,000 a minute.
    private const int EarnedInALife = 10_000;

    // When the game the character is in began: with the bot's start, until another begins (a run starts in a game of its own, and a death of the run
    // before was in another).
    private DateTime _gameSince;

    private static readonly TimeSpan TooShortALife = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The gold a swap of a mercenary of the wrong kind waits for: a new hire's price, one resurrection of theirs, and what the
    /// next visit's potions take; never more than <see cref="SwapGoldAtMost"/>.
    /// </summary>
    // (It was 10,000 always: Thornwyn, a Druid of level 12, had 3,692 and a hire is 350 at level 9, and the
    // Act 1 Rogue stayed, dying at every try for Radament, run3853-3855, 22 December 2026; so did Sereth's, run3736-3740.)
    internal int SwapGold()
    {
        var player = _roles.Player.Player();
        var level = player.Level;
        var difficulty = _roles.Act.Act.Difficulty;
        return HirelingOf(KindFor(player.Class, difficulty)) is { } hireling && (_hirelings ??= new Hirelings(_reader.Database)).HirePriceAtMost(hireling, level, difficulty) is { } price
            ? Math.Min(SwapGoldAtMost, price + ResurrectionCostAtMost() + ForPotions)
            : SwapGoldAtMost;
    }

    /// <summary>The most gold a swap waits for, and what it waits for where the table names no price.</summary>
    public const int SwapGoldAtMost = 10_000;

    // Left after it for a visit's potions and scrolls (some 30 to 90 each in Normal).
    private const int ForPotions = 1_000;

    /// <summary>Moves things in their bag for room (null: only a place already free is used).</summary>
    public ItemMover? Mover { get; init; }

    // Hired since they were last seen: the save may tell of the one before.
    private bool _newlyHired;

    // Their kind as seen in the field, else as the save tells it (a dead one is not to be seen: a bot started with them dead and of no known kind kept the
    // wrong one, run3766, 21 December 2026).
    private bool? KnownKind()
    {
        if (State.RightMercenaryKind is { } seen)
            return seen;
        if (_newlyHired || Saved() is not { } saved || (_hirelings ??= new Hirelings(_reader.Database)).Of(saved) is not { } them)
            return null;
        var (kind, difficulty) = (KindFor(_roles.Player.Player().Class, _roles.Act.Act.Difficulty), _roles.Act.Act.Difficulty);
        return HirelingOf(kind) is { } hireling && them.Kind != hireling ? false : IsKind(them.Skills, kind, difficulty);
    }

    // Their mercenary as the game holds them ready for the save, a dead one too.
    private SavedMercenary? Saved() => _reader.ReadSaveOf(_roles.Player.Player().Name)?.Mercenary;

    private DateTime _levelReadAt = DateTime.MinValue;

    private bool Hired()
    {
        if (Living() is not { } them)
            return false;
        if (them.GetStat(StatId.Level) is > 0 and var level)
            State.LastLevel = level;
        return true;
    }

    /// <summary>
    /// Why the character goes to town before a boss to bring their mercenary back: they are dead, and their resurrection is paid for and worth
    /// it (<see cref="WorthBringingBack"/>); null when they live or wait for gold.
    /// </summary>
    // (Their death at 15:12 was left as it was, and the Infector of Souls' Venom Lords were all on the Warlock alone at 15:35:
    // cursed, 103 life a second, four rejuvenations in three seconds and out of the game; Chaos Sanctuary, 19 December 2026.
    // The guides keep the mercenary alive through Act 4: Maxroll's and Icy Veins' levelling guides.)
    // (Not weighed by their last life before a boss: a Barbarian fought Duriel alone five times in a row, each time driven to
    // town with Duriel at half their life, "the mercenary stays dead for now: they lived less than 10 minutes" with 8,664 gold
    // and the 3,000 of their price, run3695-3696 02:26-02:33, 20 December 2026.)
    // (Not again when they died again on the way since the last trip for them before a boss: Radament's door sent Sereth to town
    // for them at every try, and they died in the Sewers before the character was back each time, run3739-3740 22:34-22:44, 20 December
    // 2026. Within WorthALife of that trip the character fights the boss without them; after it, they are worth a trip again.)
    public string? BringBackBeforeBoss()
    {
        if (!KnownDead() || FightLostByLeaving?.Invoke() == true || !WorthForBoss() || BringBack("the boss") is not { } why)
            return null;
        State.NeededForBoss = true;
        return why;
    }

    // Whether they are dead, as seen or, in a run that has not looked yet, as the save says.
    // (Only a death is taken from it: it is some minutes old at times, and one who died since still reads alive there.)
    // (Asked of what this run had seen alone, "the High Council comes next" was nothing at a run's start, and with 75,843 gold farmed for their 41,070 they stayed dead:
    // "they lived less than 10 minutes the last time"; run4230 07:24:36, 27 December 2026.)
    private bool KnownDead()
    {
        if (State.MercenaryDead is null && Saved() is { IsDead: true })
            State.MercenaryDead = true;
        return State.MercenaryDead == true;
    }

    /// <summary>
    /// Told in town that a boss comes next: this visit brings a dead mercenary back as <see cref="BringBackBeforeBoss"/> would from the boss's door, on the same
    /// terms (paid for beside the upkeep, and not within ten minutes of the last time for a boss). A dear one who keeps dying waits for the boss's door when it is a long walk off.
    /// </summary>
    /// <param name="where">The level the boss is in; null: not said.</param>
    public void BossNext(AreaId? where = null)
    {
        (_askedForBoss, _bossIn, _allForThem) = (false, where, false);
        if (!KnownDead() || State.NeededForBoss || UtcNow - _lastTripForBoss < WorthALife || Hired())
            return;
        // (At its door already, a portal standing there, with just the gold for them: the potions of the next trips home would have it. 50,808 gold at 18:14:55 and 46,791 at 19:54:52, 1 January 2027, and
        // under their price both times by the next wave of Baal's.)
        // (And with the gold for two: one for the boss's guards, one for the boss. Driven out of Baal's throne room eight times and dead once in eighteen minutes, alone with 92,000 to 110,000 gold;
        // run4622 to run4623 20:00:27-20:18:01, 1 January 2027.)
        if (where is { } door && PortalIn?.Invoke() == door && _shops.Purse() is var purse && ResurrectionCostAtMost() is var price && purse >= price
            && (purse < price + UpkeepKept() || purse >= 2 * price) && WorthForBoss())
        {
            Log(_logger, $"The mercenary is brought back now: the portal stands by the boss, and {(purse >= 2 * price ? "there is gold for two of them" : "the potions would take the gold below their price")} ({price:N0}, of {purse:N0}).");
            (State.NeededForBoss, _lastTripForBoss, _allForThem) = (true, UtcNow, true);
            return;
        }

        if (DiesOnTheWay())
        {
            Log(_logger, $"No life of {WorthALife.TotalMinutes:0} minutes of the mercenary's is known in this act, and they are dear: brought back at the boss's door, not for the way to it.");
            return;
        }

        var gold = _shops.Purse();
        if (gold < ResurrectionCostAtMost() + UpkeepKept() || !WorthForBoss())
        {
            _askedForBoss = true;
            Log(_logger, $"A boss comes next, and the mercenary stays dead: up to {ResurrectionCostAtMost():N0} gold for them and {UpkeepKept():N0} for repairs and potions, of {gold:N0}.");
            return;
        }

        (State.NeededForBoss, _lastTripForBoss) = (true, UtcNow);
    }

    /// <summary>The level the character's own portal stands open to (null: none stands, or not known).</summary>
    public Func<AreaId?>? PortalIn { get; init; }

    /// <summary>How many monsters stood round the character's portal as they went home by it (null: not known).</summary>
    public Func<int>? StoodRoundPortal { get; init; }

    // Whether the way back is a portal a pack was left round: whoever comes out of it with the character is dead before a blow is struck. They come along on the next way.
    // (Brought back for the way to Nihlathak and out of the portal among ten in the Halls of Pain: dead 1.2 s later; run4672 12:10:34-12:10:52, 2 January 2027.)
    private bool BackAmongAPack() => PortalIn?.Invoke() is not null && StoodRoundPortal?.Invoke() >= PackAtThePortal;

    private const int PackAtThePortal = 5;

    private AreaId? _bossIn;

    // Whether this visit's gold all goes to them, nothing of it kept for the potions: the character's portal stands by the boss.
    // ("Brought back now", with 52,297 gold for their 44,460, and refused in the same second for want of 52,460, the potions' share on top: nine tries at the Worldstone Keep alone in six
    // minutes after it; run4683 14:21:02-14:27:15, 2 January 2027.)
    private bool _allForThem;

    // Whether a boss is next for a mercenary who is dear and is not known to live long: dead before they see it. The boss's fight fetches them from its door
    // (BringBackBeforeBoss).
    // (Kessra's at 41,070 gold a time for Hephasto, three levels from the Pandemonium Fortress: dead after 2 min 23 s, 2 min 10 s and 89 s in the Outer Steppes and the Plains of
    // Despair, and Kessra off hunting for the gold of their potions; run4468 22:52:52-22:57:54, run4469 23:07:08-23:08:37, 29 December 2026.)
    // (However near the waypoint is: 42,180 gold for Hephasto, 150 steps from the River of Flame's, and dead among the Urdars of the way 16 s after they came there; run4480
    // 01:54:33-01:55:08, 30 December 2026.)
    private bool DiesOnTheWay() => _bossIn is not null && NotWorthFarming();

    // Whether a boss comes after this visit and the gold did not reach for the mercenary: asked again with what the visit's sale brings.
    // (Refused at 29,983 gold on the way to Mephisto, and 43,002 more from three finds sold ten seconds later; run4353 14:20:25-14:20:36, 28 December 2026.)
    private bool _askedForBoss;

    // Whether the town, asked for them for the boss, brings them back: no trip for a mercenary who then stays dead. (To town from Lord De Seis, their
    // seal just opened, "their resurrection is paid for", and there "the mercenary stays dead for now"; run4052 02:23:10-14, 25 December 2026.)
    private bool WorthForBoss()
    {
        var needed = State.NeededForBoss;
        State.NeededForBoss = true;
        var worth = WorthBringingBack(_shops.Purse());
        State.NeededForBoss = needed;
        return worth;
    }

    /// <summary>
    /// Why the character goes to town for their dead mercenary with monsters in the way that none of their skills hurts, as before a
    /// boss (<see cref="BringBackBeforeBoss"/>); null when they live, wait for gold or were fetched lately.
    /// </summary>
    public string? BringBackAgainstImmunes() => BringBack("those immune to them");

    /// <summary>
    /// Whether a trip to town for their dead mercenary pays on the way through a level, nothing hard ahead: the gold covers their price three
    /// times over beside the upkeep, and no trip was made for them within ten minutes (<see cref="BringBackOnTheWay"/>).
    /// </summary>
    public bool WorthATripOnTheWay() => KnownDead() && UtcNow - _lastTripForBoss >= WorthALife
        && _shops.Purse() is var gold && gold >= SmallChange * ResurrectionCostAtMost() + UpkeepKept() && !Hired() && WorthBringingBack(gold);

    /// <summary>Why the character goes to town for their dead mercenary on the way through a level; null when it does not pay (<see cref="WorthATripOnTheWay"/>).</summary>
    public string? BringBackOnTheWay() => WorthATripOnTheWay() ? BringBack("on") : null;

    // Their price so many times over is there, as gold is farmed for three times what is missing. (Ten times before: with 7,850 gold and 1,260 to
    // pay, Ysmira went on alone into Tal Rasha's Tomb, 100% to 43% life in 2 s, and was driven out 9 s after the mercenary's death; run3985 09:27:05,
    // 24 December 2026.)
    private const int SmallChange = 3;

    // So many tries in a row that drove the character out without them say that the way is not won alone: one or two may be a bad moment.
    private const int NotWonAlone = 3;

    /// <summary>
    /// Why the character goes to town for their dead mercenary with the only way on held by what none of their skills hurts; null when they live or wait for gold. However lately
    /// they were brought back: the alternative is a new game, at whose start they are paid for all the same, and all that was killed on the way lives again.
    /// </summary>
    // (Three levels of the Maggot Lair cleared, a unique Scarab at 24 % life before the Staff of Kings' chest, the portal standing and 87,811 gold there: a new game, and 31,680
    // for the mercenary in its town; run4436 14:42:56-14:43:38, 29 December 2026.)
    public string? BringBackForTheWay()
    {
        if (BringBack("on", however: true) is not { } why)
            return null;
        (State.NeededAgainstImmunes, State.HoldsTheWay) = (true, true);
        return why;
    }

    private string? BringBack(string without, bool however = false)
    {
        // (With the upkeep kept, and not within WorthALife of their last resurrection, a trip for a boss or not: Sereth paid
        // 5,070 for them at a town visit at 05:46:47, they died as they came out of their portal 8 from Diablo, the character paid 5,070 again
        // at 05:47:26, and was sent gold farming for repairs and potions, run3764, 21 December 2026.)
        if (!KnownDead() || Hired() || _shops.Purse() < ResurrectionCostAtMost() + UpkeepKept())
            return null;
        if (!however && UtcNow - _lastTripForBoss < WorthALife)
        {
            Log(_logger, $"Their mercenary died again since they were brought back {(UtcNow - _lastTripForBoss).TotalMinutes:F0} min ago: {without} without them.");
            return null;
        }

        _lastTripForBoss = UtcNow;
        return $"their mercenary is dead, and their resurrection ({ResurrectionCostAtMost():N0} gold at most) is paid for";
    }

    private DateTime _lastTripForBoss = DateTime.MinValue;

    private bool ListOpen() => _reader.IsWidgetShown(HirePanel);

    private const string HirePanel = "HireMenuPanel";

    // The texts of the hirer's list; a test's own.
    internal Func<IReadOnlyList<(string Path, string Text)>> HireListTexts { get => field ?? (() => _reader.ReadPanelTexts(HirePanel)); init; }

    // A list without the kind wanted is not opened again for a while, a new game or not. (Greiz had the same six for Osmund at five
    // visits in four games over 46 minutes, levels 35 to 40, the mercenary's gear taken off and put on again each time, half a minute and
    // once a trip from Kurast; then six others nine minutes and two games later, the one wanted among them: run4109 18:31:03 to run4113
    // 19:26:46, 25 December 2026. What changes it is not known: not every new game, nor a level gained.)
    private static readonly TimeSpan AnotherListAfter = TimeSpan.FromMinutes(30);

    internal DateTime NoneOfTheKindUntil { get; set; } = DateTime.MinValue;

    // A town by name, as a player says it ("Lut Gholein", "the Rogue Encampment"). (Stage 46.)
    private static string TownWords(AreaId town) => town switch
    {
        AreaId.RogueEncampment => "the Rogue Encampment",
        AreaId.LutGholein => "Lut Gholein",
        AreaId.KurastDocks => "the Kurast Docks",
        AreaId.PandemoniumFortress => "the Pandemonium Fortress",
        AreaId.Harrogath => "Harrogath",
        _ => town.ToString(),
    };

    // A forwarder to TownNpcs.
    private static MonsterId? Hireling(AreaId town) => TownNpcs.Of(town)?.Hireling;

    // Return on the selected entry hires it; over a living one, "This mercenary will replace your current one." comes
    // with No selected: Up to Yes, Return.
    private async Task ConfirmAsync(CancellationToken cancellationToken = default)
    {
        var had = Living()?.Id;
        bool New() => _reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Id != had);
        _input.PressKey(VirtualKeys.Return);
        if (!await WaitAsync(New, 1.5, cancellationToken).ConfigureAwait(false))
        {
            _input.PressKey(VkUp);
            // (Yes lit is in no flag either: the frames a key takes.)
            await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.Confirm", cancellationToken: cancellationToken).ConfigureAwait(false);
            _input.PressKey(VirtualKeys.Return);
            await WaitAsync(New, 3, cancellationToken).ConfigureAwait(false);
        }
    }

    // Before Act 2: the first of the town's list (Kashya's rogues), until Greiz can be reached.
    private async Task HireFirstAsync(MonsterId? npc, bool over, CancellationToken cancellationToken = default)
    {
        var goldBefore = _shops.Purse();
        if (npc is not { } at || !await _shops.ChooseOptionByKeysAsync(at, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await ConfirmAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Over a living one, only the gold paid tells.)
        if (over)
            await WaitAsync(() => _shops.Purse() < goldBefore, 1, cancellationToken).ConfigureAwait(false);
        if (Hired() && (!over || _shops.Purse() < goldBefore))
        {
            State.MercenaryDead = false;
            Log(_logger, $"Hired a mercenary at {at} for {goldBefore - _shops.Purse():N0} gold, level {State.LastLevel} (their plan's act not reached yet).");
            _roles.Proof.Proof("hired a mercenary");
        }
        else
        {
            _roles.Proof.Failure($"Could not hire a mercenary at {at}.");
            NoHireUntil = UtcNow.AddMinutes(20);
        }
    }

    // ---- The gear ----

    /// <summary>The best outfit for them of what they wear and what the character leaves; null: each item against what they wear in its place.</summary>
    public OutfitPlanner? Outfits { get; init; }

    /// <summary>
    /// Everything the mercenary wears taken off into their bag (their panel and the inventory open, each piece clicked off its slot
    /// and stowed), before they are swapped for another: the new one is geared again from it. False when a piece would not come
    /// off or found no room.
    /// </summary>
    internal async Task<bool> StripMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        return Living() is { } mercenary
            && await TakeOffAsync(ui, mercenary, [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary)], "before swapping them", cancellationToken).ConfigureAwait(false);
    }

    // What the character does better with than the mercenary: off them, and on the character at once; what lies in the stash for the mercenary comes out in its place.
    private async Task TakeBackAsync(GameUi ui, CancellationToken cancellationToken)
    {
        var player = _roles.Player.Player();
        // (Not while what this act does to the character is still worked out: GearWearer.WearOutfitAsync.)
        if (Outfits is not { } outfits || Living() is not { } mercenary || _rules.ResistWorthKnown?.Invoke(player) == false
            || outfits.WantedOffMercenary(player, _reader.ReadInventory().Items) is not { Count: > 0 } wanted
            || !await TakeOffAsync(ui, mercenary, wanted, "for the character, who does better with it", cancellationToken).ConfigureAwait(false))
            return;
        await _roles.Bus.InvokeAsync(new WearUpgrades(), cancellationToken).ConfigureAwait(false);
        await _roles.Bus.InvokeAsync(new TakeStashedUpgrades(), cancellationToken).ConfigureAwait(false);
    }

    // These pieces off the mercenary into the bag. False when one would not come off or found no room.
    private async Task<bool> TakeOffAsync(GameUi ui, Monster mercenary, IReadOnlyList<Item> pieces, string why, CancellationToken cancellationToken)
    {
        _roles.Panels.ClosePanels();
        _input.Press(_keys().MercenaryScreen);
        await WaitAsync(() => _reader.IsWidgetShown("HirelingInventoryPanel"), 2, cancellationToken).ConfigureAwait(false);
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var piece in pieces)
            {
                // Room for it made in their bag before it comes off (things in it moved where that is what it takes), or it stays on
                // them: what comes off with no room goes to the ground. (The parking counted on their bag laid
                // out anew, the strip put the Bardiche only where it already fitted, and dropped it and a Large Charm in the
                // Rogue Encampment, run3772 10:29:11-10:29:12, 21 December 2026.)
                var (width, height) = ItemGrid.SizeOf(piece);
                var room = Mover is { } mover
                    ? await mover.RoomInBagAsync(ui, width, height, cancellationToken).ConfigureAwait(false)
                    : Items.Packing.ItemPacking.PlaceInBag([.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)], width, height);
                if (room is null)
                {
                    _roles.Proof.Failure($"No room in their bag for the mercenary's {piece.Class}: it stays on them.");
                    return false;
                }

                var rect = MercenarySlotRects[_rules.MercenarySlotOf(piece, mercenary.Class)];
                ui.ClickLeftPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
                if (!await WaitAsync(() => OnCursor()?.Id == piece.Id, 2, cancellationToken).ConfigureAwait(false))
                {
                    _roles.Proof.Failure($"Could not take {piece.Class} off the mercenary {why}.");
                    return false;
                }

                await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (OnCursor() is not null)
                {
                    _roles.Proof.Failure($"No room for the mercenary's {piece.Class}, taken off {why}.");
                    return false;
                }

                Log(_logger, $"Took {piece.Quality} {piece.Class} off the mercenary {why}.");
            }

            return true;
        }
        finally
        {
            await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gives the mercenary the carried items it would do better with than with its own (a polearm, a helm, armour no use
    /// to the player): the mercenary's panel and the inventory open, the item picked up and dropped on its slot; what
    /// it wore comes back to the cursor and goes where the item was (sold later).
    /// </summary>
    internal async Task GearMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        await TakeBackAsync(ui, cancellationToken).ConfigureAwait(false);
        for (var round = 0; round < 4; round++)
        {
            if (Living() is not { } mercenary)
                return;
            var inventory = _reader.ReadInventory();
            var wears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
            var player = _roles.Player.Player();
            var equipped = Equipped();
            // (With the whole outfits weighed: what their best one has, of what they wear and what the character carries and leaves them.)
            var them = Outfits?.BestForMercenary(mercenary, player, [.. inventory.Items.Where(i => !_refusedByMercenary.Contains(i.Id)
                && i.Location is ItemLocation.Equipped or ItemLocation.Inventory or ItemLocation.Mercenary)]);
            var upgrade = Carried()
                .Where(i => them?.Holds(i.Id) ?? (_rules.IsMercenaryUpgrade(i, mercenary, wears) && !_rules.IsUpgrade(i, player, equipped) && !_refusedByMercenary.Contains(i.Id)))
                .MaxBy(i => _rules.MercenaryScore(i) ?? 0);
            if (upgrade is null)
                return;

            var slot = _rules.MercenarySlotOf(upgrade, mercenary.Class);
            var rect = MercenarySlotRects[slot];
            _roles.Panels.ClosePanels();
            _input.Press(_keys().MercenaryScreen);
            await WaitAsync(() => _reader.IsWidgetShown("HirelingInventoryPanel"), 2, cancellationToken).ConfigureAwait(false);
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            ui.ClickRightPanel(_inventory.CentreOf(upgrade));
            if (!await WaitAsync(() => OnCursor()?.Id == upgrade.Id, 2, cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not pick up {upgrade.Class} for the mercenary.");
                return;
            }

            ui.ClickLeftPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            if (!await WaitAsync(() => _reader.ReadInventory().Items.Any(i => i.Id == upgrade.Id && i.Location == ItemLocation.Mercenary), 2, cancellationToken).ConfigureAwait(false))
            {
                // (An affix that is not known asks for more than was read: not offered to them again until they have gained a level.)
                _roles.Proof.Failure($"The mercenary would not wear {upgrade.Class}; putting it back.");
                _refusedByMercenary.Add(upgrade.Id);
                if (OnCursor()?.Id == upgrade.Id)
                    Outfits?.RefuseAtLevel(upgrade, mercenary, player);
                _refusedKinds.Add((upgrade.Class, mercenary.GetStat(StatId.Level) ?? 0));
                await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }

            // (What came off is on the cursor: until it is, a second at most. A slot that held nothing gives nothing back.)
            if (wears.Any(w => _rules.MercenarySlotOf(w, mercenary.Class) == slot))
                await WaitAsync(() => OnCursor() is not null, 1, cancellationToken).ConfigureAwait(false);
            if (OnCursor() is { } off)
            {
                await _roles.Stower.StowInItsPlaceAsync(ui, upgrade, cancellationToken).ConfigureAwait(false);
                Log(_logger, $"The mercenary wears {upgrade.Quality} {upgrade.Class} instead of {off.Class}.");
            }
            else
            {
                Log(_logger, $"The mercenary wears {upgrade.Quality} {upgrade.Class}.");
            }

            _roles.Proof.Proof($"the mercenary wears {upgrade.Class}");
            await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private List<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
