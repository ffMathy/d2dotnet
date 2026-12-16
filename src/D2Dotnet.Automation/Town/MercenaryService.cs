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

// Stage 39 of docs/architecture.md: the SampleBot's mercenary (TownChores.cs: KindFor, IsKind, CheckMercenaryKind,
// HireMercenary with HiredSettled, ResurrectionCostAtMost, Hired, ListOpen, Hireling, Confirm and HireFirst,
// HireWithSaleGold, and GearMercenary with its slots and the refused sets), moved verbatim with its comments. The statics
// _refusedByMercenary and _refusedKinds are this service's state (one bot, one service: as long-lived as the statics); so
// is NoHireUntil, the HireMercenary task's at stage 37. What the town visits and the field
// keep of him (his kind, since when he stands beside her, Greiz's next entry, whether he is dead) is MercenaryState, the
// routine's TownVisitState (the same object, so both see the same). The visit's _mercenaryWantsGold stays the visit's
// (Activities.TownVisit's, one a visit): HireMercenary and HireWithSaleGold return it. The menu goes through the ShopService, the gold
// out of the stash through the GoldService, the keys through IGameInput (VirtualKeys.Down and Return; Up here), the waits
// are the game's clock with their old names and the times its TimeProvider (the system's in the bot, as DateTime.UtcNow
// was). What was still the bot's, ILegacyTownServices (the player, the town, the dialog's and panels' close, Failure,
// Proof) and ILegacyMercenary (travel, the acts reached, the difficulty, gold farming, the cursor's stow), is since stage 69
// (step 14) the TownServiceRoles, the Traveler, the WaypointRegistry, the act's map and the IGoldRequests (Farming's
// FundsRequests), the same calls in the same order. The log lines
// go through [LoggerMessage] in the same words. Stage 42: the kind is her class's profile's MercenaryPlan on the difficulty
// played (KindFor's table is Profiles.Generic's, the Fire Sorceress's plan the same Act 2 Defensive guard throughout).
// Stage 46: the hire is at the plan's town (MercenaryPlan.HireIn: Lut Gholein's Greiz for every build before, so the same
// for them; the Rogue Encampment's Kashya for the War Cry Barbarian's Act 1 Fire Rogue), and a Rogue's kind is read from
// the arrows he shoots (Fire Arrow or Cold Arrow), as a Rogue puts no aura on her.

/// <summary>
/// What the town visits and the field keep of the mercenary between visits: whether he is of the class's kind, since
/// when he stands beside her, the next entry of Greiz's list to hire, and whether he is dead.
/// </summary>
/// <remarks>
/// TownChores' statics <c>_rightKind</c>, <c>_besideSince</c>, <c>_nextEntry</c> and <c>MercenaryDead</c>, moved at
/// stage 37 into the routine's TownVisitState, and here at stage 39 (TownVisitState is one), so the L3 MercenaryService
/// keeps them. They lived as long as the process; one instance a bot keeps that.
/// </remarks>
public class MercenaryState
{
    /// <summary>What the field showed of the mercenary's kind (null: not looked at yet since he was hired or brought back).</summary>
    public bool? RightMercenaryKind { get; set; }

    /// <summary>Since when the mercenary stands beside her (<see cref="DateTime.MaxValue"/>: not beside her).</summary>
    public DateTime MercenaryBesideSince { get; set; } = DateTime.MaxValue;

    /// <summary>The next entry of Greiz's list to hire when the kind was wrong, and how many were tried (at most four).</summary>
    public int NextHireEntry { get; set; }

    /// <summary>
    /// Whether her mercenary is dead (null: not known yet), for the rows of a hireling's menu (Resurrect above Hire):
    /// set when he dies, when one is seen alive, when a resurrection fails or succeeds, and when the hireling's list
    /// opens on the Resurrect row's place (none dead).
    /// </summary>
    public bool? MercenaryDead { get; set; }

    /// <summary>When he died in the field (null: not seen).</summary>
    public DateTime? MercenaryDiedAt { get; set; }

    /// <summary>
    /// Whether, with him dead, she has had to leave a monster that none of her skills hurt: he is worth bringing back however
    /// short his last life was. Cleared once he is back.
    /// </summary>
    public bool NeededAgainstImmunes { get; set; }
}

/// <summary>
/// The mercenary: which kind a class takes, hired or brought back in town, judged by his aura in the field, and geared
/// with what she carries that he would do better with.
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
    // his level: not offered again, nor bought for him. The items by their unit id, which is the game's: game-scoped,
    // forgotten with each new game (a unit id of the old game is another item in the new one, which was never offered
    // to him; behaviour commit of stage 39). The kinds at his level hold across games and stay.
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
    /// <param name="rules">What an item is worth to him.</param>
    /// <param name="state">What the visits and the field keep of him (the routine's TownVisitState).</param>
    /// <param name="roles">The roles that were the SampleBot's (her, the town, what she carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="traveler">The travel to the hireling's town and back (made late: the travel's legs talk to NPCs and fight on the way).</param>
    /// <param name="waypoints">The acts she has been in (their towns reached), in this difficulty.</param>
    /// <param name="funds">Gold farming asked for, when the hire or the resurrection cannot be paid.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Her class's profile, whose mercenary plan names his kind (the built-in ones when null).</param>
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
    }

    /// <summary>What the visits and the field keep of him.</summary>
    public MercenaryState State { get; }

    /// <summary>No hire tried before this (after one failed).</summary>
    public DateTime NoHireUntil { get; set; } = DateTime.MinValue;

    /// <summary>Whether he was dead when the bot last ran; null: not remembered.</summary>
    public MercenaryDeathRecord? Deaths { get; init; }

    private DateTime UtcNow => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>True when the mercenary refused an item of the kind at his level: none bought for him.</summary>
    public bool IsRefusedKind(ItemId item, int level) => _refusedKinds.Contains((item, level));

    /// <summary>True when the mercenary refused the item: not offered to him again (this game).</summary>
    public bool Refused(UnitId item) => _refusedByMercenary.Contains(item);

    /// <summary>The items refused by their unit id forgotten (a new game: its unit ids are other items).</summary>
    public void ForgetGame() => _refusedByMercenary.Clear();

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
        return default;
    }

    // ---- The kind ----

    // The guides (icy-veins fireball sorceress, gameslikefinder's mercenary guide, maxroll; read 2026-11-30): the Act 2
    // mercenary for nearly every build; Holy Freeze (Defensive, Nightmare) the safe choice for a caster who stays back,
    // Might (Offensive) for those who fight up close. (Stage 42 of docs/architecture.md: the profile's MercenaryPlan holds
    // it, Profiles.Generic the old class table: a Sorceress or a Necromancer the Defensive guard, the others the Offensive.)
    /// <summary>The kind of mercenary her class's profile takes on <paramref name="difficulty"/>.</summary>
    public MercenaryKind KindFor(CharacterClass characterClass, Difficulty difficulty) => _profiles.For(characterClass).Mercenary.For(difficulty);

    /// <summary>
    /// A Rogue's kind (Act 1: Fire Arrow or Cold Arrow) by the arrows he shoots: true when one of his element flies by him
    /// (within <paramref name="within"/>), false when one of the other's does, null when neither does (not shooting yet).
    /// Not a Rogue: false (another act's mercenary is not of an Act 1 kind). (Stage 46 of docs/architecture.md: a Rogue puts
    /// no aura on her, so <see cref="IsKind"/> cannot tell; her own arrows are not hers to count, a Barbarian shoots none.)
    /// </summary>
    public static bool? IsRogueKind(Monster mercenary, IEnumerable<Missile> missiles, MercenaryKind kind, double within = 5)
    {
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(missiles);
        if (mercenary.Class != MonsterId.Rogue2)
            return false;
        var wanted = kind == MercenaryKind.Act1Fire ? "fire" : "cold";
        foreach (var missile in missiles)
        {
            if (missile.Position.DistanceTo(mercenary.Position) > within || missile.Name is not { } name
                || !name.Contains("arrow", StringComparison.OrdinalIgnoreCase))
                continue;
            if (missile.Element.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                return true;
            if (missile.Element.Equals("fire", StringComparison.OrdinalIgnoreCase) || missile.Element.Equals("cold", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return null;
    }

    // Not an arrow that may be another's: an Amazon's own, or that of an archer near who shoots the same (monstats.txt).
    internal static bool MayBeHis(Missile missile, MainPlayer player, MissileHazards table, IEnumerable<Monster> monsters)
    {
        if (missile.Name is not { } name)
            return false;
        return !table.ClassSkillsOf(name).Any(s => player.Skills.TryGetValue(s, out var points) && points.Level > 0)
               && table.MonstersOf(name) is var archers
               && !monsters.Any(m => !m.IsMercenary && archers.Contains(m.Class) && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(missile.Position) <= 40);
    }

    /// <summary>True for a kind hired in Act 1 (a Rogue), whose kind shows in his arrows, not in an aura.</summary>
    public static bool IsRogue(MercenaryKind kind) => kind == MercenaryKind.Act1Fire;

    // True when the mercenary by her is of the kind: by the aura state it puts on her (Holy Freeze puts none on her:
    // then neither of the Nightmare guard's others, Might or Thorns). Only out of town: auras do nothing in town (four
    // were hired in a row there, each "not of the kind", none with any aura).
    /// <summary>True when the auras on her say the mercenary beside her is of <paramref name="kind"/> on <paramref name="difficulty"/>.</summary>
    public static bool IsKind(MainPlayer player, MercenaryKind kind, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(player);
        var nightmare = difficulty == Difficulty.Nightmare;
        return kind switch
        {
            MercenaryKind.Act2Defensive => nightmare ? !player.HasState(StateId.Might) && !player.HasState(StateId.Thorns) : player.HasState(StateId.Defiance),
            _ => player.HasState(nightmare ? StateId.Might : StateId.BlessedAim),
        };
    }

    /// <summary>
    /// Out of town, with the mercenary beside her (within 6) for two seconds: whether he is of the class's kind, read
    /// from her aura states and kept until the next hire (the town visit swaps a wrong one). Cheap; called often.
    /// </summary>
    public void CheckMercenaryKind()
    {
        if (State.RightMercenaryKind is not null || _reader.ReadMainPlayer() is not { } player || player.Area.IsTown())
            return;
        if (_reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= 6)
            is not { } beside)
        {
            State.MercenaryBesideSince = DateTime.MaxValue;
            return;
        }

        if (State.MercenaryBesideSince == DateTime.MaxValue)
            State.MercenaryBesideSince = UtcNow;
        if (UtcNow - State.MercenaryBesideSince < TimeSpan.FromSeconds(2))
            return;
        var kind = KindFor(player.Class, _roles.Act.Act.Difficulty);
        // (Stage 46: a Rogue by his arrows, once he shoots; not judged before.)
        if (IsRogue(kind))
        {
            if (IsRogueKind(beside, _reader.ReadMissiles().Where(m => MayBeHis(m, player, _reader.Database.MissileHazards, _reader.ReadMonsters())), kind) is not { } rogue)
                return;
            State.RightMercenaryKind = rogue;
            Log(_logger, rogue
                ? $"The mercenary is {kind} (his arrows are of its element)."
                : $"The mercenary is not {kind} (a {beside.Class} whose arrows are not of its element): swapped at the next town visit only if he wears nothing.");
            return;
        }

        // No Act 2 aura on her at all (stunned, or his aura not reached her yet: "states Stunned, Warmth, FireMastery,
        // Alignment" judged one wrong and he was swapped, his gear lost): not judged now.
        if (_roles.Act.Act.Difficulty != Difficulty.Nightmare
            && !player.HasState(StateId.Defiance) && !player.HasState(StateId.Prayer) && !player.HasState(StateId.BlessedAim))
            return;
        State.RightMercenaryKind = IsKind(player, kind, _roles.Act.Act.Difficulty);
        Log(_logger, State.RightMercenaryKind.Value
            ? $"The mercenary is {kind} (states {string.Join(", ", player.States)})."
            : $"The mercenary is not {kind} (states {string.Join(", ", player.States)}): swapped at the next town visit only if he wears nothing.");
    }

    // ---- The hire ----

    /// <summary>Whether her mercenary, known to be dead, waits for more gold than she has.</summary>
    public bool WaitsForGold() => State.MercenaryDead == true && WorthBringingBack(_shops.Purse()) && WaitsForGold(Hired(), true, _shops.Purse(), GoldForHim());

    /// <summary>
    /// Whether a mercenary known to be dead waits for the gold: less of it (<paramref name="gold"/>, carried and stashed)
    /// than <paramref name="atMost"/>, the most his resurrection can cost.
    /// </summary>
    public static bool WaitsForGold(bool hired, bool dead, int gold, int atMost) => !hired && dead && gold < atMost;

    /// <summary>
    /// A mercenary the gold did not reach, seen to again after the sale once she has the most it can cost: the mercenary
    /// is seen to before the sale, which is where her gold comes from (run2612: "Could not resurrect the mercenary at
    /// Kashya (gold 9513)", then 35,846 gold from the sale at Charsi 14 s later, and the ten minutes of no hiring after
    /// the failure ahead of her). Measured against the resurrection's top price (<see cref="ResurrectionCostAtMost()"/>,
    /// above any hire's), not against the gold at the failure: any gain over that sent her back for a try that failed
    /// the same way. Asked only when this visit's hire went without for want of gold (the town visit, Activities.TownVisit, keeps that).
    /// </summary>
    /// <returns>Whether the hire went without for want of gold again (the visit's flag).</returns>
    public async Task<bool> HireWithSaleGoldAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (_shops.Purse() < GoldForHim() || Hired())
            return false;
        NoHireUntil = DateTime.MinValue;
        // (The shop she sold in may still be open.)
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return await HireMercenaryAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A mercenary when none follows her, of one kind all game long (see <see cref="KindFor"/>; hired in every act's
    /// town before, a new kind each act). A dead one is first resurrected, at any town's hireling NPC, so its gear is
    /// kept; with too little gold for that, gold farming is asked for, and no new one hired over it (that loses the
    /// gear). A new one only at the Act 2 town (Greiz), checked by its aura, up to four from his list.
    /// </summary>
    /// <returns>
    /// True when it left her without a mercenary for want of gold (too little for any, or the resurrection not paid for):
    /// the visit's sale may bring it (<see cref="HireWithSaleGoldAsync"/>).
    /// </returns>
    public async Task<bool> HireMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var (her, difficulty) = (_roles.Player.Player().Name, _roles.Act.Act.Difficulty);
        // (Only a death is taken from the record: it is kept in town, so one who died in the field before the bot was started
        // anew still reads alive there, and he was looked for as one to hire, the gold his resurrection costs not asked after.)
        if (State.MercenaryDead is null && Deaths?.WasDead(her, difficulty) == true)
            State.MercenaryDead = true;
        if (State.MercenaryDead == true)
            Deaths?.Died(her, difficulty, State.MercenaryDiedAt ?? UtcNow);
        try
        {
            return await SeeToMercenaryAsync(ui, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (State.MercenaryDead is { } dead)
                Deaths?.Keep(her, difficulty, dead);
        }
    }

    private async Task<bool> SeeToMercenaryAsync(GameUi ui, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var kind = KindFor(_roles.Player.Player().Class, _roles.Act.Act.Difficulty);
        var total = inventory.Gold + inventory.StashGold.Sum();
        // Whether one follows her, looked for up to 5 s: just in a game (or in town), a living one is not read at once
        // (one was "resurrected" at Tyrael beside her, who resurrects none; taken for gone, he would have been replaced).
        var hired = await HiredSettledAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var mercenaryWantsGold = false;
        // One the field showed of another kind: swapped for the next of Greiz's list (one a visit, judged again in the
        // field), up to four tries, with 10,000 gold or more.
        // Never one who wears gear: a new one comes bare, and his armour, helm and polearm were bought again each time
        // (a 106,496 Gothic Plate among them; 284,603 gold on mercenary gear in one day). His aura matters far less.
        var geared = inventory.Items.Any(i => i.Location == ItemLocation.Mercenary);
        // (Stage 46: the hirer of her plan's town: Greiz in Lut Gholein for every build before, Kashya for an Act 1 Rogue.)
        var hireIn = _profiles.For(_roles.Player.Player().Class).Mercenary.HireIn;
        var hirer = Hireling(hireIn) ?? MonsterId.Greiz;
        var hirerAct = hireIn.GetAct();
        var swap = hired && State.RightMercenaryKind == false && !geared && State.NextHireEntry < 4 && total >= 10_000 && _waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act);
        if (!hired && (State.MercenaryDead ?? geared) && !WorthBringingBack(total))
        {
            State.MercenaryDead = true;
            Log(_logger, $"The mercenary stays dead for now: he lived less than {WorthALife.TotalMinutes:0} minutes the last time, and bringing him back costs up to {ResurrectionCostAtMost():N0} of her {total:N0} gold.");
            return false;
        }

        if (!hired && total < 3_000)
        {
            // Too little gold for any mercenary: gold farmed for one (she fought Act 4 alone for hours at 2,835).
            mercenaryWantsGold = true;
            _funds.Request(Math.Max(3_000, ResurrectionCostAtMost()), ForHire);
            return mercenaryWantsGold;
        }
        // Known dead (or, before anything was seen of him, his gear is still there), and less than his resurrection can
        // cost: not asked again before the gold is there (a walk to the hireling and his menu, 30 s of each farming
        // round, for "you do not have enough gold").
        if (WaitsForGold(hired, State.MercenaryDead ?? geared, total, GoldForHim()))
        {
            State.MercenaryDead = true;
            if (GoldForHim() is var both && total >= ResurrectionCostAtMost())
                Log(_logger, $"The mercenary waits: of her {total:N0} gold {both - ResurrectionCostAtMost():N0} are kept for her own weapon or armour first.");
            _funds.Request(GoldForHim(), ForResurrection);
            return true;
        }

        if ((hired && !swap) || UtcNow < NoHireUntil)
            return mercenaryWantsGold;
        if (swap)
            Log(_logger, $"The mercenary is not {kind}: {hirer}'s entry {State.NextHireEntry + 1} instead.");

        var home = _roles.Town;
        if (Hireling(home) is null && !_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
            return mercenaryWantsGold;
        try
        {
            // Act 4's town hires none out, but Tyrael brings one back: asked first, there (the trip to Lut Gholein and back
            // is two loads, half a minute).
            if (!swap && Hireling(home) is null && (State.MercenaryDead ?? geared))
            {
                if (await ResurrectAsync(ui, TownNpcs.Of(home)!.Reviver, [1, 0], cancellationToken).ConfigureAwait(false) == Revival.Back)
                    return mercenaryWantsGold;
                // (Once a visit: one failure, whatever it was, had every later visit go round by Lut Gholein until the bot started anew.)
                Log(_logger, "Tyrael did not bring the mercenary back.");
            }

            // A town with no hireling: Lut Gholein's
            // Greiz, for the resurrection first (a dead one was replaced there at once, his gear lost).
            // (Stage 46: the plan's town, Lut Gholein for every build before.)
            if (Hireling(home) is null || (swap && home != hireIn))
            {
                Log(_logger, swap ? $"To {TownWords(hireIn)} for another {kind} one." : $"No mercenary: to {TownWords(hireIn)}, to bring him back or hire one.");
                await _traveler.Value.TravelToAsync(hireIn, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // A dead one brought back, its gear with it: the menu's second option is Resurrect when one is dead, else
            // Hire (which opens the list: none dead).
            if (!swap && Hireling(_roles.Town) is { } here)
            {
                var revival = await ResurrectAsync(ui, here, [1], cancellationToken).ConfigureAwait(false);
                if (revival == Revival.Back)
                    return mercenaryWantsGold;
                if (revival == Revival.NoneDead)
                {
                    State.MercenaryDead = false;
                }
                else
                {
                    var purse = _reader.ReadInventory();
                    (State.MercenaryDead, mercenaryWantsGold) = (true, true);
                    _roles.Proof.Failure($"Could not resurrect the mercenary at {here} (gold {purse.Gold}): not hiring a new one over it.");
                    _funds.Request(GoldForHim(), ForResurrection);
                    NoHireUntil = UtcNow.AddMinutes(10);
                    return mercenaryWantsGold;
                }
            }

            // A new one: before Act 2, the first of the town's list (Kashya's rogues); else of the class's kind, from Greiz.
            // (Stage 46: before the plan's act, the first of the town's list; else from the plan's hirer.)
            if (_roles.Town != hireIn)
            {
                if (!_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
                {
                    await _gold.WithdrawGoldAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await HireFirstAsync(Hireling(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false);
                    return mercenaryWantsGold;
                }

                await _traveler.Value.TravelToAsync(hireIn, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // All the gold on her for a new one (what is left over 25,000 goes back at the visit's end).
            await _gold.WithdrawGoldAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);

            // One hire: the list's next entry (the first for one that died unbought); its kind judged in the field.
            var entry = swap ? State.NextHireEntry : 0;
            if (await _shops.ChooseOptionByKeysAsync(hirer, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                for (var i = 0; i < entry; i++)
                {
                    _input.PressKey(VirtualKeys.Down);
                    // (The entry lit is in no flag the reader has: the frames the game takes a key in.)
                    await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.HireMercenary", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await ConfirmAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Hired())
            {
                State.NextHireEntry = entry + 1;
                State.MercenaryDead = false;
                (State.RightMercenaryKind, State.MercenaryBesideSince) = (null, DateTime.MaxValue);
                Log(_logger, $"Hired a mercenary at {hirer} (the list's entry {entry + 1}); whether he is {kind} shows out of town.");
                _roles.Proof.Proof("hired a mercenary");
                MercenaryBought();
            }
            else
            {
                _roles.Proof.Failure($"Could not hire a mercenary at {hirer} (gold {_reader.ReadInventory().Gold}).");
                NoHireUntil = UtcNow.AddMinutes(20);
                _funds.Request(Math.Max(3_000, ResurrectionCostAtMost()), ForHire);
            }
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_roles.Town != home)
                await _traveler.Value.TravelToAsync(home, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return mercenaryWantsGold;
    }

    private enum Revival
    {
        Back,
        NoneDead,
        Failed,
    }

    // A dead one brought back, its gear with it, by the first of the menu's rows that does it. He is paid from what she
    // carries and the stash's personal tab, as the shops are: gold is fetched first only from the shared pages; when it
    // fails all the same with less carried than it can cost, all of it is taken out and he is asked once more.
    private async Task<Revival> ResurrectAsync(GameUi ui, MonsterId reviver, int[] rows, CancellationToken cancellationToken)
    {
        await _gold.BringWithinReachAsync(ui, ResurrectionCostAtMost(), cancellationToken).ConfigureAwait(false);
        // (He was there all along, only read late: in a game just entered.)
        if (Hired())
        {
            State.MercenaryDead = false;
            return Revival.Back;
        }

        for (var withAllGold = false; ; withAllGold = true)
        {
            foreach (var row in rows)
            {
                var before = GoldService.WithinReach(_reader.ReadInventory());
                await _shops.ChooseOptionByKeysAsync(reviver, () => Hired() || ListOpen(), settle: 2, option: row, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (Hired())
                {
                    // (The gold goes down a moment after he stands there: run2613 logged "for 0 gold", the panel
                    // showing 30,279 then 7,599 gold, 22,680 paid. Waited for, a second at most, for the log.)
                    await WaitAsync(() => GoldService.WithinReach(_reader.ReadInventory()) != before, 1, cancellationToken).ConfigureAwait(false);
                    var paid = before - GoldService.WithinReach(_reader.ReadInventory());
                    (State.RightMercenaryKind, State.MercenaryBesideSince) = (null, DateTime.MaxValue);
                    (State.MercenaryDead, State.MercenaryDiedAt) = (false, null);
                    Deaths?.BroughtBack(_roles.Player.Player().Name, _roles.Act.Act.Difficulty, UtcNow);
                    Log(_logger, $"Resurrected the mercenary at {reviver}, with its gear, for {paid} gold (the menu's row {row + 1}).");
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
            if (withAllGold || purse.Gold >= ResurrectionCostAtMost() || purse.StashGold.Sum() <= 0)
                return Revival.Failed;
            Log(_logger, $"{reviver} did not bring the mercenary back with {purse.Gold:N0} gold carried: once more with the stash's.");
            await _gold.WithdrawGoldAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    // What gold is asked for.
    private const string ForHire = "a mercenary", ForResurrection = "the mercenary's resurrection";

    // He is there: no gold farmed for him any more.
    private void MercenaryBought()
    {
        _funds.Bought(ForResurrection);
        _funds.Bought(ForHire);
    }

    // Hired, looked at for up to 5 s (true as soon as he is seen).
    private async Task<bool> HiredSettledAsync(CancellationToken cancellationToken = default)
    {
        // (Known dead: nobody to wait for. It was 5 s standing at every visit of the farming for his own gold.)
        if (!await _clock.UntilAsync(Hired, TimeSpan.FromSeconds(State.MercenaryDead == true ? 0 : 5), "TownChores.HiredSettled", cancellationToken).ConfigureAwait(false))
            return false;

        State.MercenaryDead = false;
        return true;
    }

    /// <summary>
    /// The most resurrecting the mercenary can cost: the game's min(int(level * level / 2) * 15, 50,000) at his level,
    /// which is never above hers (9,180 at 35, 9,720 at 36, 10,830 at 38, 22,680 at 55: the logs and Kashya's menu).
    /// </summary>
    // The last price paid, the measure before, was learnt only once one was paid, and from the carried gold, which the
    // game spares by drawing on the stash ("for 0 gold"): the farm stopped at 12,000 and the visit failed on "You do not
    // have enough gold for that" with 10,254 against 22,680 (run2107 and run2254, Kashya).
    public int ResurrectionCostAtMost() => ResurrectionCostAtMost(_roles.Player.Player().Level);

    /// <summary>The most resurrecting the mercenary can cost with her at <paramref name="level"/>.</summary>
    public static int ResurrectionCostAtMost(int level) => Math.Min(level * level / 2 * 15, 50_000);

    /// <summary>The gold kept for something better than him (the base of her own weapon); null: none.</summary>
    public Func<int>? GoldKept { get; init; }

    // What he costs at most, with what is kept for her own weapon: a few thousand for a runeword's base come before his 30,000.
    private int GoldForHim() => ResurrectionCostAtMost() + (GoldKept?.Invoke() ?? 0);

    // (Nightmare, level 64, 2026-12-14: 30,720 gold for a life of 15, 52, 15 and then 2 minutes, where she earned some 3,000
    // a minute: ten minutes pay for him. At 12:23 the two minutes left her 27,000, too little for her own weapon.)
    private static readonly TimeSpan WorthALife = TimeSpan.FromMinutes(10), ForgottenAfter = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether a dead mercenary is worth his price with this much gold: yes, but after a life of under ten minutes only when
    /// as much again (and what is kept for her weapon) stays with her; an hour after that death he is tried again.
    /// </summary>
    /// <param name="gold">Her gold, carried and stashed.</param>
    // (His need first: with him dead after a life of under ten minutes, Baal's waves in Nightmare had Doom Knights immune to
    // her fire stand on her until she left the game, round after round, her experience a minute down from 307,000 to 120,000,
    // run2875 to run2877, 16 December 2026.)
    public bool WorthBringingBack(int gold) =>
        State.NeededAgainstImmunes
        || Deaths?.LastLife(_roles.Player.Player().Name, _roles.Act.Act.Difficulty) is not { Died: { } died } life
        || died - life.Back >= WorthALife || UtcNow - died >= ForgottenAfter || gold >= ResurrectionCostAtMost() + GoldForHim();

    private bool Hired() => _reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);

    private bool ListOpen() => _reader.IsWidgetShown("HireMenuPanel");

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
        var had = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)?.Id;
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
    private async Task HireFirstAsync(MonsterId? npc, CancellationToken cancellationToken = default)
    {
        if (npc is not { } at || !await _shops.ChooseOptionByKeysAsync(at, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await ConfirmAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (Hired())
        {
            State.MercenaryDead = false;
            Log(_logger, $"Hired a mercenary at {at} (Greiz not reached yet).");
            _roles.Proof.Proof("hired a mercenary");
        }
        else
        {
            _roles.Proof.Failure($"Could not hire a mercenary at {at}.");
            NoHireUntil = UtcNow.AddMinutes(20);
        }
    }

    // ---- The gear ----

    /// <summary>The best outfit for him of what he wears and what she leaves; null: each item against what he wears in its place.</summary>
    public OutfitPlanner? Outfits { get; init; }

    /// <summary>
    /// Gives the mercenary the carried items it would do better with than with its own (a polearm, a helm, armour no use
    /// to the player): the mercenary's panel and the inventory open, the item picked up and dropped on its slot; what
    /// it wore comes back to the cursor and goes where the item was (sold later).
    /// </summary>
    public async Task GearMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        for (var round = 0; round < 4; round++)
        {
            if (_reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is not { } mercenary)
                return;
            var inventory = _reader.ReadInventory();
            var wears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
            var player = _roles.Player.Player();
            var equipped = Equipped();
            // (With the whole outfits weighed: what his best one has, of what he wears and what she carries and leaves him.)
            var his = Outfits?.BestForMercenary(mercenary, player, [.. inventory.Items.Where(i => !_refusedByMercenary.Contains(i.Id)
                && i.Location is ItemLocation.Equipped or ItemLocation.Inventory or ItemLocation.Mercenary)]);
            var upgrade = Carried()
                .Where(i => his?.Holds(i.Id) ?? (_rules.IsMercenaryUpgrade(i, mercenary, wears) && !_rules.IsUpgrade(i, player, equipped) && !_refusedByMercenary.Contains(i.Id)))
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
                // (An affix that is not known asks for more than was read: not offered to him again until he has gained a level.)
                _roles.Proof.Failure($"The mercenary would not wear {upgrade.Class}; putting it back.");
                _refusedByMercenary.Add(upgrade.Id);
                if (OnCursor()?.Id == upgrade.Id)
                    Outfits?.RefuseAtLevel(upgrade, mercenary, player);
                _refusedKinds.Add((upgrade.Class, mercenary.GetStat(StatId.Level) ?? 0));
                await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }

            // (What came off is on the cursor: until it is; 200 ms caps a slot that held nothing, the fixed wait it was.)
            await _clock.UntilAsync(() => OnCursor() is not null, TimeSpan.FromMilliseconds(200), "TownChores.GearMercenary", cancellationToken).ConfigureAwait(false);
            if (OnCursor() is { } off)
            {
                ui.ClickRightPanel(_inventory.CentreOf(upgrade));
                await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false);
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
