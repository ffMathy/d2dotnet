using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.CompilerServices;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of the architecture's migration: the SampleBot's pick-up (Bot.Loot.cs): PickUpNearby, RecoverQuestItems, IgnoreItem
// and QuestItems, with the items left for good (_unreachableItems, Ignored here) and the tries at each (_pickTries),
// moved verbatim with their comments. Bot.IsWanted is the IPickupPolicy (DefaultPickupPolicy, pure) and, when it says
// NeedsRoom, the TownTripCheck's selling trip, asked at the same moment as the code did (IsWanted below). The walk is the
// Walker's, the click through memory, the room made for a quest item and the immunities were the seams' then
// (ILegacyNavigation, ILegacyInteraction). The times are the clock's TimeProvider (the system's in the bot, so the same as DateTime.UtcNow).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the retreat is the IWalkState's, the click on an item the
// IUnitClicks' ClickAsync (the UnitRef the bot made of the seam's arguments) and the failure the ProofTrail's.
// Stage 69 (step 13): the ILegacyInteraction seam is retired: the immunities are the MonsterQueries' IsImmune and the room
// made for a quest item the InventoryKeeper's (since 18 December 2026 the command MakeRoom), as the bot answered.

/// <summary>The pick-up: the items worth it on the ground near them, nearest first and quest items before all.</summary>
public sealed class LootCollector : INearbyLoot, IQuestLoot, IPickupReach
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IFieldUpkeep _upkeep;
    private readonly IPlayerGrid _grid;
    private readonly MonsterQueries _monsters;
    private readonly IScreenAim _aim;
    private readonly IWalkState _walk;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly IPickupPolicy _policy;
    private readonly TownTripCheck _trips;
    private readonly ILogger _logger;

    private readonly HashSet<UnitId> _unreachableItems = [];
    // Those the monsters led the character away from once: left the second time.
    private readonly HashSet<UnitId> _ledAwayFrom = [];
    private readonly Dictionary<UnitId, int> _pickTries = [];

    /// <summary>A pick-up deciding with <paramref name="policy"/>, a valuable find with no room sent to <paramref name="trips"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check between the steps.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="walk">The retreat (no pick-up with monsters near, unless retreating).</param>
    /// <param name="clicks">The click on an item, through the game's memory.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="bus">The commands' bus: the walk up to an item, and the room made for a quest item (<see cref="Items.MakeRoom"/>).</param>
    /// <param name="reader">The items on the ground and carried, their mercenary.</param>
    /// <param name="input">The plain click on gold.</param>
    /// <param name="clock">The wait for an item to leave the ground.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="policy">What is picked up.</param>
    /// <param name="trips">The selling trip for a valuable find with no room.</param>
    /// <param name="logger">The log lines.</param>
    public LootCollector(HeartbeatPlayer player, IFieldUpkeep upkeep, IPlayerGrid grid, MonsterQueries monsters, IScreenAim aim, IWalkState walk, IUnitClicks clicks, ProofTrail proof, Wolverine.IMessageBus bus, GameReader reader,
        IGameInput input, IGameClock clock, IActivityReporter reporter, IPickupPolicy policy, TownTripCheck trips,
        ILogger<LootCollector>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(trips);
        (_player, _walk, _clicks, _proof, _bus, _reader, _input, _clock, _reporter, _policy, _trips) =
            (player, walk, clicks, proof, bus, reader, input, clock, reporter, policy, trips);
        (_upkeep, _grid, _monsters, _aim) = (upkeep, grid, monsters, aim);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>How far off items are gone for on the way (wider while gold farming).</summary>
    public int PickupReach { get; set; } = 15;

    /// <summary>
    /// What the monsters near are to them (null: none at all may be within 10). With it, an item is picked up beside those that
    /// are no danger to them while the character does: a champion's drop lay there for one straggler.
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>The hunt for gold its time is told to (null: none).</summary>
    public GoldHunt? Hunt { get; init; }

    /// <summary>Breaks a pick-up off when their life falls fast or monsters that are a danger come near (null: never).</summary>
    public PerilWatch? Peril { get; init; }

    /// <summary>Whether what lies at a spot is left for now, as the ground on the way to it is stepped out of (<see cref="Combat.HazardService.LeadsAmongCorpses(Point)"/>); a quest's item never is. Null: nothing is.</summary>
    public Func<Point, bool>? WaitsAt { get; init; }

    // Too much to stand at: monsters the character could fight about the spot, that are a danger for the moment it takes, or a pack
    // their mercenary is losing to.
    private bool Beset(MainPlayer player, Point spot) =>
        _monsters.Enemies(spot, Engagement is null ? 10 : 14).Concat(_monsters.ComingToBurst(spot)).DistinctBy(m => m.Id).Where(m => !_monsters.IsImmune(player, m) || Engagement is not null).ToList() is { Count: > 0 } near
        && (Engagement?.Of(player, spot, near, ThreatStay.Working).IsDanger ?? true)
        || _monsters.OnTheMercenary(player).Count > 0 || Peril?.StruckOfLate(player, Now(), _monsters) == true;

    /// <summary>Quest items the bot picks up too (the Scroll of Inifuss, the Horadric Malus...).</summary>
    public HashSet<ItemId> QuestItems { get; } = [];

    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    // (Stage 69, step 15: the ILegacyQuestSteps seam's KeepQuestItem, which the bot answered as QuestItems.Add(item).)
    public void KeepQuestItem(ItemId item) => QuestItems.Add(item);

    /// <summary>The items left for good in this game (dropped for want of room, or never picked up after three tries).</summary>
    public IReadOnlyCollection<UnitId> Ignored => _unreachableItems;

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => InteractionLog.Line(_logger, line);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>Leaves the item where it is: never picked up in this game (one dropped for want of room).</summary>
    public void Ignore(UnitId id) => _unreachableItems.Add(id);

    /// <summary>A new game: its unit ids are other items, none of them left lying.</summary>
    public void ForgetGame()
    {
        _unreachableItems.Clear();
        _ledAwayFrom.Clear();
        _pickTries.Clear();
        _left.Clear();
        _waiting.Clear();
        _neededRoom.Clear();
    }

    // What was left lying, and what the character had and was then: not weighed again until that changes, or a minute later. (Weighing
    // one asks the runewords, the outfits and the gear; with a dozen drops about, each look at the ground took 100 to 736 ms,
    // Durance of Hate 2, 14 December 2026, 18:27.)
    private readonly Dictionary<UnitId, (int As, DateTime At)> _left = [];
    private static readonly TimeSpan LeftFor = TimeSpan.FromMinutes(1);

    // (Their belt is left out: no gear is weighed by it. Gold and potions, which are, are asked about each time.)
    private static int AsTheCharacterIs(MainPlayer player, Inventory inventory, Monster? mercenary)
    {
        var stamp = new HashCode();
        foreach (var i in inventory.Items.Where(i => i.Location is not (ItemLocation.Ground or ItemLocation.Vendor or ItemLocation.Belt)))
            stamp.Add((i.Id, i.Location, i.IsIdentified));
        stamp.Add((player.GetStat(StatId.Level), mercenary?.Id));
        return stamp.ToHashCode();
    }

    /// <summary>
    /// True when <paramref name="item"/> on the ground is picked up: the policy's Take; its NeedsRoom (a valuable find
    /// with no room) a selling trip when one is due, after which it is taken when it fits.
    /// </summary>
    public async Task<bool> IsWantedAsync(Item item, MainPlayer player, Inventory inventory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(inventory);
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        var lasting = item.Class != ItemId.Gold && !item.IsPotion;
        var asTheCharacterIs = lasting ? AsTheCharacterIs(player, inventory, mercenary) : 0;
        if (lasting && _left.TryGetValue(item.Id, out var left) && left.As == asTheCharacterIs && Now() - left.At < LeftFor)
            return false;
        var decision = _policy.Decide(item, new PickupContext(player, inventory, mercenary));
        if (lasting && decision.Verdict == PickupVerdict.Leave)
            _left[item.Id] = (asTheCharacterIs, Now());
        return decision.Verdict switch
        {
            PickupVerdict.Take => true,
            // (The selling trip IsWanted made at this moment: the TownTripCheck's.)
            PickupVerdict.NeedsRoom => await TripForRoomAsync(item, cancellationToken).ConfigureAwait(false),
            _ => false,
        };
    }

    // The selling trip for room, its time kept apart: the weighing's Slow line counted a whole trip to town as weighing, 25 s
    // (Hell's Jail, run3592 23:10:07-23:10:33).
    private async Task<bool> TripForRoomAsync(Item item, CancellationToken cancellationToken)
    {
        var start = Now();
        try
        {
            _neededRoom.Add((item.Class, item.Position));
            return await _trips.NoRoomForAsync(item, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _awayForRoom += Now() - start;
        }
    }

    private TimeSpan _awayForRoom;

    // What had no room: asked about before anything else, which would take the room made for it. Known by its kind and where it lies, as it has another id once
    // the character has been to town. (A Bec-de-Corbin with five sockets for the mercenary's Obedience, two charms left in the stash for it: gold and a Magic Sun
    // Spirit nearer to the portal were picked up first, and it was left lying; run4392 00:39:13-00:39:37, 29 December 2026.)
    private readonly HashSet<(ItemId Class, Point Position)> _neededRoom = [];

    /// <summary>
    /// Walks to the quest items lying on the ground in sight (a Horadric Staff dropped for want of room) and picks them
    /// up: a quest item left lying is lost with the game.
    /// </summary>
    public async Task RecoverQuestItemsAsync(CancellationToken cancellationToken = default)
    {
        var (inventory, from) = (_reader.ReadInventory(), Player().Position);
        var lying = inventory.Items
            .Where(i => i.Location == ItemLocation.Ground && i.IsQuestItem && !_unreachableItems.Contains(i.Id) && !inventory.HoldsAnother(i))
            .OrderBy(i => from.DistanceTo(i.Position))
            .ToList();
        foreach (var item in lying.Take(3))
        {
            Log($"The {item.Class} lies at {item.Position}: picking it up.");
            QuestItems.Add(item.Class);
            if (Player().Position.DistanceTo(item.Position) > 3)
                await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), item.Position, ArriveWithin: 2, Fight: false), cancellationToken).ConfigureAwait(false);
            await PickUpNearbyAsync(6, cancellationToken).ConfigureAwait(false);
        }
    }

    // (Stage 69, step 11: the walk's loot errand's pick-up, within the default range, as ILegacyWalk.PickUpNearbyAsync
    // forwarded it.)
    Task INearbyLoot.PickUpNearbyAsync(CancellationToken cancellationToken) => PickUpNearbyAsync(cancellationToken: cancellationToken);

    // The quest's own items, wherever one lies in what the game has loaded round them. (Hephasto fell to a Meteor on the
    // mercenary's pack 25 off, their hammer past the 15 of the pick-up on the way: the character went on to the forge, where they "was not
    // seen", and off to level for the quest.)
    private const int QuestItemReach = 60;

    // A quest's item, or a rune too rare to be left: fetched also with monsters about, and never given up on.
    private bool IsFetched(Item item) => QuestItems.Contains(item.Class) || item.IsQuestItem || KeepPolicy.IsPrized(item);

    // What the character wants and passed over for the monsters standing over it: fetched from this far off once they are gone. (A plain Broad Sword
    // for their Spirit, 7 minutes into looking for one: monsters stood over it, a corpse was opened meanwhile, and from there it lay past the 15 of
    // the pick-up on the way; run4021 19:46:12, 24 December 2026.)
    // (Nor is what room was made for in town seen from the portal else: a unique Colossus Crossbow of Diablo's lay past the 15, a belt and a Scale Mail nearer by took its room;
    // run4515 14:12:56-14:12:59, 30 December 2026.)
    private const int WaitingReach = 40;
    private readonly HashSet<UnitId> _waiting = [];

    /// <summary>
    /// Picks up the potions and gold on the ground within <paramref name="range"/>, and the quest's items within 60,
    /// nearest first.
    /// </summary>
    public async Task PickUpNearbyAsync(int range = 15, CancellationToken cancellationToken = default)
    {
        // (Gold farming: wider, Fire Ball kills at 20 and more, and their drops were left lying as the character walked on.)
        range = Math.Max(range, PickupReach);
        using var pickingUp = Hunt?.Doing(HuntWork.PickingUp);
        for (var picked = 0; picked < 12; picked++)
        {
            var player = Player();
            // Not with monsters close (they stand over the items, and pick ups neither fight nor drink): the fight first,
            // the items after it.
            await _upkeep.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            // A quest's item is fetched all the same (as below). (Hell's Dark Wood: three Brutes came up as the Tree of
            // Inifuss dropped its scroll, the pick-up took nothing, and the quest stopped with the scroll at their feet, run 2933.)
            var beset = !_walk.Retreating && Beset(player, player.Position);
            var inventory = _reader.ReadInventory();
            if (beset && !inventory.Items.Any(i => i.Location == ItemLocation.Ground && IsFetched(i) && !inventory.HoldsAnother(i)
                    && !_unreachableItems.Contains(i.Id) && player.Position.DistanceTo(i.Position) <= Math.Max(range, QuestItemReach)))
                return;
            // (Asked one after the other, quest items first (loot picked up before Khalim's Flail took its room), then the
            // nearest, until one is wanted: all that lay there were weighed again after each pick-up, for what the character has had
            // changed, 150 to 370 ms each time at the council's drops.)
            var looked = Now();
            var awayBefore = _awayForRoom;
            Item? item = null;
            // Only what lies in their own level: one across its edge is fetched by walking into the next level, and what the character
            // was doing went on as if the character were still in theirs. (Run3754 00:54:51: bolts picked up across the Flayer Jungle's
            // edge took them into the Great Marsh; "Could not activate the FlayerJungle waypoint", "Could not find the entrance
            // to FlayerDungeonLevel1", and home by portal to walk back from town.)
            // (No map of their level known, a test's or a level not read yet: nothing to tell apart, every item is theirs.)
            MapGrid? grid = null;
            var gridRead = false;
            AreaId? LevelOf(Point p)
            {
                if (!gridRead)
                {
                    gridRead = true;
                    try
                    {
                        grid = _grid.GridHere();
                    }
                    catch (ArgumentException)
                    {
                    }
                }

                return grid?.LevelAt(p)?.Id;
            }

            foreach (var i in inventory.Items.Where(i => i.Location == ItemLocation.Ground && !_unreachableItems.Contains(i.Id) && !inventory.HoldsAnother(i)
                         && player.Position.DistanceTo(i.Position) <= (QuestItems.Contains(i.Class) || KeepPolicy.IsPrized(i) ? Math.Max(range, QuestItemReach) : _waiting.Contains(i.Id) || _neededRoom.Contains((i.Class, i.Position)) ? Math.Max(range, WaitingReach) : range)
                         && (LevelOf(i.Position) is not { } level || level == player.Area))
                         .OrderBy(i => IsFetched(i) ? 0 : _neededRoom.Contains((i.Class, i.Position)) ? 1 : 2).ThenBy(i => player.Position.DistanceTo(i.Position)).ToList())
            {
                // Nor one with monsters standing over it, the same 10 round it: it waits until they are dead. (The character gave up the
                // shot at a pack in the Chaos Sanctuary so as not to walk into it, then went for the potion under it: 50% life
                // and home by portal.) A quest's item is fetched all the same.
                // (Nor is one asked about: room is made for it as it is picked up. With no monster about and a full bag the Scroll of Inifuss "needed room", the trip to
                // town for it was refused for the one just made, and the character stood beside it for a minute until the bot stopped; run4317 06:17:57-06:18:57, 28 December 2026.)
                if (!IsFetched(i) && (beset || !await IsWantedAsync(i, player, inventory, cancellationToken).ConfigureAwait(false)))
                    continue;
                if (!IsFetched(i) && WaitsAt?.Invoke(i.Position) == true)
                    continue;
                if (_walk.Retreating || IsFetched(i) || !Beset(player, i.Position))
                {
                    item = i;
                    break;
                }

                if (i.Class != ItemId.Gold && !i.IsPotion && !WantedGuard.GivesWay(i) && _waiting.Add(i.Id))
                    Log($"The {WantedGuard.NameOf(i)} is wanted, with monsters over it: fetched once they are gone.");
            }

            var away = _awayForRoom - awayBefore;
            if ((Now() - looked - away).TotalMilliseconds is > 100 and var took)
                Log($"Slow: weighing what lies on the ground took {took:F0} ms{(away > TimeSpan.Zero ? $" (and {away.TotalSeconds:F1} s on a trip to town for room)" : "")}.");
            if (item is null)
                return;

            // (From the walk to it until it is in the bag, a peril breaks the pick-up off: the fight or the flight comes
            // first. 2026-12-16: picking up gold, monsters took them dangerously low, looked at only before each item.) The
            // pick-up is a run of the step scope (.claude/rules/flow-and-interrupts.md): the peril is asked at each of its marks and by the
            // walk to the item, and the pick-up stops at the next mark once it has said why.
            // A quest's own item by nothing: it is one click, what the quest is for is theirs then, and a life that runs low takes the character out all the same.
            // (Khalim's Brain lay at their feet, Witch Doctor Endugu dead: broken off four times in four seconds at 80 % of their life, "their life fell by 13% in 1 s",
            // by four Soul Killers nothing of theirs hurts, and the game left without it; run4451 18:57:02-18:57:07, 29 December 2026.)
            var quest = IsFetched(item);
            var breakOff = QuestItems.Contains(item.Class) || item.IsQuestItem ? null : Peril?.BreakOff(Player, Now, quest ? null : () => !_walk.Retreating && Beset(Player(), Player().Position));
            var run = await Steps.RunForAsync(async ct =>
            {
                using (Steps.Task($"picking up the {WantedGuard.NameOf(item)}"))
                {
                    await Steps.MarkAsync("", ct).ConfigureAwait(false);
                    return await PickUpAsync(item, breakOff, ct).ConfigureAwait(false);
                }
            }, breakOff, cancellationToken).ConfigureAwait(false);
            var done = run.Result;
            if (done.BrokenOff)
            {
                Log($"Picking up the {item.Class} broken off: {done.Why}.");
                return;
            }

            if (!run.Value)
                return;
        }
    }

    // Walks to the item and picks it up, a mark at each point where a peril may break it off; false when the pick-up
    // is over for now (no room for a quest item, given up on).
    private async Task<bool> PickUpAsync(Item item, Func<string?>? breakOff, CancellationToken cancellationToken)
    {
        var picking = $"picking up the {WantedGuard.NameOf(item)}{(Hunt is { On: true, SaidNoMagic: true } ? "; magic items are left lying now" : "")}";
        await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);
        var player = Player();
        // (One click on what lies in the open makes the game walk there and take it: a walk of the bot's own first was 0.6 s of standing between one item and the next, 252 times in
        // twenty runs, 1 and 2 January 2027. Where that click got them nowhere the next try walks.)
        var inTheOpen = player.Position.DistanceTo(item.Position) <= ClickedFrom && !_pickTries.ContainsKey(item.Id) && OpenTo(item, player.Position);
        if (player.Position.DistanceTo(item.Position) > 3 && !inTheOpen)
        {
            // (Ended once the character comes no nearer to it for a while: gold behind a ruined wall the map takes for open ground held them
            // 18 s, and the walk's to-and-fro failed the leg to the Arreat Plateau beside it, three times, until the bot
            // stopped; run3784, 14:53-14:58, 21 December 2026. An item not reached is left below, like one not picked.)
            var wanted = IsFetched(item);
            // (Nearer by the way there, not as the crow flies: on the way round a wall the character comes no nearer in a straight line, and a
            // Diamond was given up 4 s into the walk to it, run3883 23:48:39, 22 December 2026. Found anew each second from where the character
            // is, not measured along the first one: the walk may go another way, and where a way bends round a wall the point of it nearest to the
            // character can lie across the wall, so that they seemed nearer than they were ever after; two scrolls and two heaps of gold were
            // left 4 s into walks that went well, run3918 13:35:23, run3921 14:03:50, 23 December 2026. The way too long for what lies there
            // is not begun.)
            IReadOnlyList<Point>? WayFrom(Point from) => _grid.GridHere().FindPathTo(from, p => p.DistanceTo(item.Position) <= 2, maxLength: LongestWayTo(player.Position.DistanceTo(item.Position)));
            var way = WayFrom(player.Position);
            if (way is null && !wanted)
            {
                _unreachableItems.Add(item.Id);
                Log($"The {item.Class} at {item.Position} is too long a way round, though only {player.Position.DistanceTo(item.Position):F0} off: left lying.");
                return true;
            }

            double Left(Point from) => way is null ? from.DistanceTo(item.Position) : WayFrom(from)?.Count - 1 ?? double.PositiveInfinity;
            var (nearest, since, measured, grown, givenUp) = (Left(player.Position), Now(), Now(), false, false);
            var asked = Now();
            var ledAway = false;
            List<string> ways = [$"{nearest:F0}"];
            bool NoNearer()
            {
                // (The walk asks at every step of it: what lies between two askings is a door opened or a fight on the way, not walking. Gold and a
                // Ring were left with a door's 1.2 to 1.5 s in their 4; run3986 09:29:32 and 09:30:43, 24 December 2026.)
                var away = Now() - asked;
                asked = Now();
                if (away > NotWalking)
                    (since, measured) = (since + away, measured + away);
                if (givenUp || Now() - measured < TimeSpan.FromSeconds(1))
                    return givenUp;
                measured = Now();
                var now = Left(Player().Position);
                ways.Add(double.IsInfinity(now) ? "too far round" : $"{now:F0}");
                // (The walk keeps clear of monsters rather than fight them: with a pack running at the character it led off, away from the item and
                // the pack both, 8 steps to it and 40 four seconds later, with not a shot; run4110 18:45:33-18:45:41, 25 December 2026. Over at
                // once, and the pack is fought.)
                if (now > nearest + WayGrown && _monsters.Enemies(Player().Position, LedAwayBy).Any())
                    return givenUp = ledAway = true;
                // (A wall the map did not have, met on the way: measured from the new way on, once, as the character walks it well. Six heaps of gold were left 4 s into such a way, 12 steps off at the least
                // and 45 left to walk; run3933 16:56:13-17:02:00, 23 December 2026.)
                if (now < nearest - 1 || now > nearest + WayGrown && !grown && !double.IsInfinity(now))
                    (nearest, since, grown) = (now, Now(), grown || now > nearest);
                return givenUp = Now() - since > NoNearerFor;
            }
            await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), item.Position, ArriveWithin: 2, Fight: false,
                Until: () => !wanted && NoNearer() || breakOff?.Invoke() is not null, What: $"the {WantedGuard.NameOf(item)}"), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);
            if (ledAway && !wanted && Player().Position.DistanceTo(item.Position) > 3 && _ledAwayFrom.Add(item.Id))
            {
                Log($"Monsters lead them away from the {item.Class} ({string.Join(", ", ways)} steps to it): those first.");
                return false;
            }

            if (Player().Position.DistanceTo(item.Position) > 3 && givenUp && !wanted)
            {
                if (IsBehindBones(item))
                    return false;
                _unreachableItems.Add(item.Id);
                _proof.Failure($"Could not reach the {item.Class} at {item.Position}: no nearer to it for {NoNearerFor.TotalSeconds:F0} s, {(Left(Player().Position) is var left && double.IsInfinity(left) ? "a way too long" : $"{left:F0} steps")} left at {Player().Position}, {nearest:F0} at the least (second by second: {string.Join(", ", ways)}). Left lying.");
                return true;
            }
        }

        await RoundToAsync(item, breakOff, cancellationToken).ConfigureAwait(false);
        await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);

        if (IsFetched(item))
        {
            await _bus.InvokeAsync(new MakeRoom(item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1, DropKept: item.IsQuestItem), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);
        }

        // (Nothing the character may drop makes room for it: to town to sell and stash, and back for it.)
        if ((item.IsQuestItem || KeepPolicy.IsPrized(item)) && !InventoryRoom.Fits(_reader.ReadInventory().Items, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1)
            && !await _trips.NoRoomForAsync(item, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // (Not while the character still casts, the teleport onto it: the click through memory waits that out, MemoryUnitTargeter.Casting.)
        // The item clicked through the game's memory (see ClickTargets).
        var clicked = await ClickItemAsync(item, cancellationToken).ConfigureAwait(false);

        // Gold is small and not always reported under the cursor: a plain low click on it (a miss only walks a step).
        if (!clicked && item.Class == ItemId.Gold)
        {
            _aim.Aim(Player().Position, item.Position, 5);
            _input.LeftClick();
            clicked = true;
        }

        // (A click lost, and 2 s waited before the next: 14 times in run 2658 to 2665, nearly all on an item the character had just
        // teleported onto. The character stands idle and the item lies there still: clicked again at once.)
        var (deadline, presses) = (Now().AddSeconds(2), 1);
        DateTime? idleSince = null;
        while (clicked && Now() < deadline && Lies(item))
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "PickUpNearby", cancellationToken: cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);
            var mode = Player();
            idleSince = mode.IsIdle ? idleSince ?? Now() : null;
            if (idleSince is not { } since || Now() - since < ClickLost || presses >= 3 || !Lies(item))
                continue;
            (presses, idleSince) = (presses + 1, null);
            Log($"The click on the {item.Class} did nothing, the character stands {mode.Position.DistanceTo(item.Position):F1} from it (mode {mode.Mode}, the way to it {(OpenTo(item, mode.Position) ? "open" : "blocked")}): clicked again.");
            await ClickItemAsync(item, cancellationToken).ConfigureAwait(false);
        }

        // (The last point a peril breaks it off: what follows only counts the try.)
        await Steps.MarkAsync(picking, cancellationToken).ConfigureAwait(false);
        if (!clicked || Lies(item))
        {
            if (!IsFetched(item) && IsBehindBones(item))
                return false;
            // Items lying on top of each other: the click can take the other one. Three tries, then leave it.
            _pickTries[item.Id] = _pickTries.GetValueOrDefault(item.Id) + 1;
            if (clicked && _pickTries[item.Id] < 3)
                return true;
            // (A quest item is tried again on the next pick up, never given up on.)
            if (!IsFetched(item))
                _unreachableItems.Add(item.Id);
            else
            {
                _pickTries.Remove(item.Id);
                _proof.Failure($"Could not pick up {item.Class} at {item.Position}; trying again later.");
                return false;
            }
            _proof.Failure($"Could not pick up {item.Class} at {item.Position} ({(clicked ? "clicked, but it stayed" : "never under the cursor")}).");
        }
        else
            Log($"Picked up {(item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted ? item.Quality + " " : "")}{item.Class}.");
        return true;
    }

    // Whether standing bones keep them from it, said in the log: it is fetched another time, as bones fall of themselves, 24 s after the cast.
    // (A Full Rejuvenation Potion inside a Bone Prison of theirs, 3 steps off, was left for good a second before they did, a rune and a potion outside another; run4562 02:26:05 and
    // 02:17:40, 31 December 2026.)
    private bool IsBehindBones(Item item)
    {
        var here = Player().Position;
        if (here.DistanceTo(item.Position) <= 3 || !_monsters.StandingBones(here, BonesAbout).Any())
            return false;
        Log($"Bones stand between them and the {WantedGuard.NameOf(item)}: fetched once they have fallen.");
        return true;
    }

    // Their mode while the character casts, how long that may take, and how long the character stands idle beside an item before its click is taken
    // for lost (the click itself has given the game 200 ms by then).
    private static readonly TimeSpan ClickLost = TimeSpan.FromMilliseconds(100);

    // How long a walk to an item may bring them no nearer to it before it is left: a cap on a wait whose end the game cannot
    // tell (a stalled walk keeps them idle; the walk's own "going round" took 2 s each time there).
    private static readonly TimeSpan NoNearerFor = TimeSpan.FromSeconds(4);

    // How far from the character a standing piece of a Bone Prison or a Bone Wall is what keeps them from an item: a ring's width.
    private const int BonesAbout = 10;

    // A gap between two askings of the walk longer than this was not spent walking (a step of it takes some 50 ms, a search for a way 100 to 200).
    private static readonly TimeSpan NotWalking = TimeSpan.FromMilliseconds(400);

    // By how many steps the way to an item has to grow to be another way: round something the map did not have.
    private const double WayGrown = 5;

    // The monsters a walk without a fight keeps clear of, that far off at the most.
    private const int LedAwayBy = 25;

    // From how far off an item in the open is clicked at once, in subtiles: a run of a second, and well on the screen.
    private const int ClickedFrom = 12;

    // The longest way on foot, in steps, that is gone for an item this far off in a straight line: round a wall or a fence, not round half the level.
    private static int LongestWayTo(double distance) => (int)(2 * distance) + 30;

    private bool Lies(Item item) => _reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Ground);

    // Whether nothing they would have to walk round lies between the two.
    private bool OpenTo(Item item, Point from) => _grid.GridHere().IsLineClear(from, item.Position, Maps.CollisionMap.BlockWalking);

    // Round to the item's own side of what lies between: the game walks a click straight, and two steps off across a bench it does nothing (a
    // Scroll of Identify in the Outer Cloister clicked nine times in 7 s and left, run3945 19:45:41-19:45:48, 23 December 2026). With no way
    // round in reach it is clicked from here, should the map be wrong.
    private async Task RoundToAsync(Item item, Func<string?>? breakOff, CancellationToken cancellationToken)
    {
        var here = Player().Position;
        if (OpenTo(item, here))
            return;
        var grid = _grid.GridHere();
        if (grid.FindPathTo(here, p => p.DistanceTo(item.Position) < 1.5 && grid.IsLineClear(p, item.Position, Maps.CollisionMap.BlockWalking),
                maxLength: LongestWayTo(here.DistanceTo(item.Position))) is not { Count: > 1 } way)
        {
            return;
        }

        await _bus.InvokeAsync(new Navigation.WalkTo(grid, way[^1], ArriveWithin: 1, Fight: false, Until: () => breakOff?.Invoke() is not null), cancellationToken).ConfigureAwait(false);
    }

    private Task<bool> ClickItemAsync(Item item, CancellationToken cancellationToken) =>
        _clicks.ClickAsync(new UnitRef(UnitType.Item, item.Id, item.Position, "Item", null, (0, -5)), cancellationToken: cancellationToken);
}
