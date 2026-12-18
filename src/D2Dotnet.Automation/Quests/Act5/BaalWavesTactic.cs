using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the waves and Baal of the SampleBot's EveOfDestructionQuest (QuestsAct5.cs) moved
// verbatim into BaalWavesTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): Baal's five
// waves fought from beside his throne until his portal is open, the waves' loot picked up, the portal taken, and Baal
// found in the Worldstone Chamber and fought. The bot's calls became the seams' (Boss.Fight the FightBoss of
// ILegacyQuestSteps; a fight passing Baal on his throne over, the enemies about her, the nearest open ground and the
// inputs sent ILegacyActQuests'), Bot.Log the quests' logger, Stuck a NavigationStuckException, Clock.Sleep and
// DateTime.UtcNow the services' clock (with the same names). The quest's static _wavesBegunAt is the tactic's state
// (section 7's table): whoever runs Eve of Destruction keeps one tactic, so it is kept over a trip to town and back.
// Departures, and why: the quest holds it and asks it, as for the tactics of stages 56 and 57 (Baal is placed nowhere
// the BossFighter's walk could reach until the waves are beaten); the kill line and picture are named by the context
// ("Baal killed.", as before).

/// <summary>
/// Baal: his five waves of minions fought in the Throne of Destruction from beside his throne until he has gone
/// through his portal, the portal taken, and Baal fought in the Worldstone Chamber.
/// </summary>
public sealed class BaalWavesTactic : IBossTacticSteps, Activities.IWaveLevelling
{
    private readonly QuestServices _services;

    // When a wave's leader was last seen: the waves are begun. (Kept over a trip to town and back, within a quarter of an
    // hour: the same game's waves.)
    private DateTimeOffset _wavesBegunAt = DateTimeOffset.MinValue;

    // Near enough to her waiting spot, both for going there and for being there. (Gone to beyond 6 but arrived within 10, she
    // walked to it again every 200 ms loop, standing 7 to 10 off, 1.2 s idle each time: runs 2902-2905, 16 December 2026.)
    private const int AsideWithin = 10;

    // Where the waves come out (where a wave's leader was first seen, alive), the leaders seen, and the last area skill
    // laid there. (One game's: unit ids and the throne's place.)
    private Point? _comeOut;
    private readonly HashSet<UnitId> _leaders = [];
    private DateTimeOffset _laid = DateTimeOffset.MinValue;

    // How often it is laid while none is about: a Meteor falls in about a second, Blizzard lasts four.
    private static readonly TimeSpan LayEvery = TimeSpan.FromSeconds(1.2);

    // How far from the throne its room reaches (kolbot's throne-room box is 50 wide and 75 deep, the throne near its top).
    private const int ThroneRoom = 45;

    /// <summary>The waves and Baal through <paramref name="services"/>.</summary>
    public BaalWavesTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>True in the Throne of Destruction or the Worldstone Chamber.</summary>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area is AreaId.ThroneOfDestruction or AreaId.WorldstoneChamber;
    }

    /// <summary>
    /// Out of the Worldstone Chamber: the waves fought until Baal's portal is open, and the portal taken. Then the boss the
    /// context tells (Baal) found and fought; true when he was killed.
    /// </summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        var killed = new StrongBox<bool>();
        await _services.Runner.RunAsync(Fight(context, killed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return killed.Value;
    }

    /// <inheritdoc/>
    public Routine Fight(BossContext context, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(killed);
        return ct => FightCore(context, killed, ct);
    }

    private async IAsyncEnumerable<RoutineMark> FightCore(BossContext context, StrongBox<bool> killed, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            await foreach (var mark in BeatTheWaves(null, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        bool BaalNear() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m));
        await foreach (var mark in bot.Explore(BaalNear)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in bot.KillBoss(m => m.IsEnemy && context.IsBoss(m), context.Name, killed)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    /// <inheritdoc/>
    public Task LevelOnWavesAsync(Func<bool> until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        return BeatTheWavesAsync(cancellationToken, until);
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // The waves fought in the Throne of Destruction until Baal's portal is open; then through it.
    private Task BeatTheWavesAsync(CancellationToken cancellationToken, Func<bool>? levelling = null) =>
        _services.Runner.RunAsync(ct => BeatTheWaves(levelling, ct), cancellationToken: cancellationToken);

    // The waves as a routine (docs/architecture/supervisor.md 7.4): her walks, fights and pick-ups nested, the wait between
    // waves told as one, so the panel says she waits, not the walk before.
    private async IAsyncEnumerable<RoutineMark> BeatTheWaves(Func<bool>? levelling, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        DateTimeOffset Now() => clock.Time.GetUtcNow();

        // (The portal object is there from the start, before the waves: open once Baal has left his throne, seen
        // from close by. Taken for open at once, she went for the portal with the first wave not yet out.)
        Point? throneSeen = null;
        // (Kept over a trip to town and back, within a quarter of an hour: the same game's waves.)
        var wavesBegun = Now() - _wavesBegunAt < TimeSpan.FromMinutes(15);
        bool PortalOpen()
        {
            if (!bot.ReadObjects().Any(o => o.Class == ObjectId.BaalsPortal))
                return false;
            var baal = bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone);
            if (baal is not null)
            {
                throneSeen = baal.Position;
                return false;
            }

            // (Or, never seen, where the map puts the throne, from within 20: there he is always in sight. After a
            // restart with his waves beaten she cleared the empty room beside it, the portal taken for shut.)
            // (30 from the map's spot too: her waiting spot before the throne is 25 off it, and in a game whose waves were
            // beaten before a restart she waited there 5 minutes at a time for a first wave that never came, run2902-2905.)
            return throneSeen is { } seen && bot.Player().Position.DistanceTo(seen) <= 30
                   || bot.PresetMonster(MonsterId.BaalThrone) is { } preset && bot.Player().Position.DistanceTo(preset) <= 30;
        }

        // (Baal on his throne is out of sight from the level's entrance: where the map places him, else there was
        // only standing at the entrance, fighting nothing.)
        Point? throne = bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone)?.Position
            ?? bot.PresetMonster(MonsterId.BaalThrone);
        Log($"Eve of Destruction: Baal's throne at {throne?.ToString() ?? "no known spot"}.");
        if (throne is null)
            await foreach (var mark in bot.Explore(() => bot.ReadMonsters().Any(m => m.Class == MonsterId.BaalThrone))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        // Only the monsters of the throne room, where the waves come out: the rest of the level is not worth the time (the
        // user, 15 December 2026).
        static bool Between(Point from, Point to, Point m) =>
            m.DistanceTo(from) + m.DistanceTo(to) <= from.DistanceTo(to) + 10;
        bool InTheRoom(Monster m) => m.Class != MonsterId.BaalThrone && (throne is not { } room || m.Position.DistanceTo(room) <= ThroneRoom);
        // The waves come out before the throne: fought there until Baal has gone through his portal.
        var until = Now().AddMinutes(12);
        var lastFight = Now();
        var lastInputs = _services.InputCount;
        // (Levelling, his portal counts only once a wave's leader has been seen: from the throne room he was taken for gone
        // before any wave, and she left after 40 s each time for a new game. 15 December 2026, 22:47.)
        // (Levelling: over once the fifth wave's leader has come out and none is left about. Baal on his throne is not in
        // sight from her spot, so he was taken for gone through his portal the moment the first wave came out: she left
        // before it reached her, 22:54, 15 December 2026.)
        var leadersBefore = _leaders.Count;
        // Where the last walk to her waiting spot ended short of it.
        Point? endedShort = null;
        // (Levelling too, his portal open: the waves were beaten before she came, in the same game kept over a restart.)
        bool Over() => PortalOpen() || levelling is not null
            && _leaders.Count - leadersBefore >= 5 && !_services.Enemies(bot.Player().Position, 80).Any(m => m.Class != MonsterId.BaalThrone);
        while (!Over() && Now() < until && levelling?.Invoke() != true)
        {
            throne ??= bot.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone)?.Position;
            // Waited for off to the side of the throne (26 east, 15 south of it), out of where the waves come out:
            // 11 in front of it, the fourth wave came out on top of her and killed her.
            // (The spot itself is off the platform's edge: walked to forever. The nearest open ground to it, and
            // near it is near enough.)
            // (16 east, 18 south since the area skill laid ahead: 26 east was out of its reach of the spot they come out at.)
            // (The open aisle straight south of the throne, 4 east and 27 south of it: kolbot's Baal.js waiting spot, 10 behind
            // where the waves come out, with nothing between. 17 east, 20 south was among the pillars: she stuck behind one
            // as wave 2 came on and died, 23:06, 15 December 2026.) Only gone to while none is near: walking back to it with
            // the wave on her, she never fought.
            // (Not again from where the last walk there ended short of it: that walk would end there again, and every
            // 200 ms loop would start it anew, the stop-and-start the AsideWithin above was for.)
            if (throne is { } at && _services.NearestWalkable(new Point(at.X + 4, at.Y + 27), 10) is { } aside
                && bot.Player().Position.DistanceTo(aside) > AsideWithin && !(endedShort is { } end && bot.Player().Position.DistanceTo(end) <= 2)
                && !_services.Enemies(bot.Player().Position, 20).Any(InTheRoom)
                // (Nor while they stand between her and it, or on it: got clear of the Doom Knights 20 off, she teleported
                // straight back through them to the spot and left the game at 45 %, run2881 09:18:28.)
                && !_services.Enemies(bot.Player().Position, 80).Any(m => InTheRoom(m) && (m.Position.DistanceTo(aside) <= 15
                    || Between(bot.Player().Position, aside, m.Position))))
            {
                var from = bot.Player().Position;
                // (Within 10: closer, at the platform's edge, the last steps went nowhere, 5 to 7 s at a time.)
                await foreach (var mark in bot.Walk(aside, arriveWithin: AsideWithin, until: PortalOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                // (Told when it ends short: where, how far off, and from where, to find what holds her there.)
                if (bot.Player().Position is var stood && stood.DistanceTo(aside) > AsideWithin && !PortalOpen())
                {
                    endedShort = stood;
                    Log($"Eve of Destruction: the walk to her waiting spot at {aside} ended {stood.DistanceTo(aside):F0} off it, at {stood} (from {from}); "
                        + "waiting here, not walked again from here.");
                }
            }
            // A wave's leader (Baal Subject 1 to 5, super uniques) seen: the waves have begun.
            // (Their bodies too: Baal Subject 4 was fought and killed on the walk back from town, never seen alive here.)
            if (bot.ReadMonsters().FirstOrDefault(m => m.Type == MonsterType.SuperUnique && bot.Player().Position.DistanceTo(m.Position) <= 60) is { } leader)
            {
                wavesBegun = true;
                _wavesBegunAt = Now();
                // Where a wave's leader is first seen, alive and before the throne, is where the waves come out.
                if (leader.GetStat(StatId.Life) > 0 && !_leaders.Contains(leader.Id) && throne is { } t && leader.Position.DistanceTo(t) <= 25)
                {
                    _leaders.Add(leader.Id);
                    _comeOut = leader.Position;
                    Log($"Eve of Destruction: {leader.Class} came out at {Math.Round(leader.Position.X - (double)t.X)} east, {Math.Round(leader.Position.Y - (double)t.Y)} south of the throne.");
                }
            }
            await foreach (var mark in _services.FightNearby(40, InTheRoom)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // The waves over (none about, Baal not in sight): up to his throne, where his portal is seen to be open. (It
            // is taken for open only from within 30 of it: after the fifth wave she stood 40 off, waiting in silence.)
            // (From beyond those 30 only: from beyond 20 it took her off her waiting spot, 27 from the throne, and back,
            // 4 times a second and 1.2 s idle each, while her mercenary died alone, run2862, 05:37, 16 December 2026.)
            var spot = throne ?? throneSeen;
            if (wavesBegun && spot is { } seat && bot.Player().Position.DistanceTo(seat) > 30
                && !_services.Enemies(bot.Player().Position, 80).Any(m => m.Class != MonsterId.BaalThrone)
                && !bot.ReadMonsters().Any(m => m.Class == MonsterId.BaalThrone))
            {
                Log($"Eve of Destruction: no monster about and Baal not in sight; up to his throne at {seat}.");
                await foreach (var mark in bot.Walk(seat, arriveWithin: 15, until: PortalOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                throneSeen ??= seat;
            }
            if (!_services.Enemies(bot.Player().Position, 30).Any())
            {
                // (Said, not left to the last walk: the panel read "walking to a Super Mana Potion on the ground" as she
                // stood waiting, run2873, 16 December 2026.)
                yield return new RoutineMark(wavesBegun ? "waiting for Baal's next wave" : "waiting for Baal's first wave");
                // Her belt refilled from her bag between waves: standing on her spot no walk refills it. (Run2862, 05:37, 16
                // December 2026: 0 healing in the belt and 4 Greater Healing potions in the bag, her mercenary left at 15% to
                // the Venom Lords and dead.)
                if (_services.Acts.Belt is { } belt)
                    await belt.RefillBeltWhenQuietAsync(cancellationToken).ConfigureAwait(false);
                // The next wave comes out into her area skill: laid where they come out while none is about.
                if (throne is { } th && _services.Acts.Precast is { } precast && Now() - _laid > LayEvery
                    && bot.Player() is var her && her.GetStat(StatId.Mana) >= her.GetStat(StatId.MaxMana) / 2)
                {
                    var comeOut = _comeOut ?? new Point(th.X + 4, th.Y + 17);
                    if (await precast.LayAsync(comeOut, "where Baal's next wave comes out", cancellationToken).ConfigureAwait(false))
                        _laid = Now();
                }

                // (Before the waves only: between them the loot lies before the throne, where the next comes
                // out; she went for it after Baal Subject 4 and wave 5's minions killed her there in a second.)
                if (!wavesBegun)
                    await foreach (var mark in bot.PickUp(25)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                // Quiet for a while: the waves wait for the throne room's own monsters to die, some out of reach
                // of the spot beside it (she stood there 80 s with no wave): the room before the throne cleared.
                // (Only before the first wave: between waves, before the throne is where the next one comes out.)
                if (!wavesBegun && Now() - lastFight > TimeSpan.FromSeconds(8) && throne is { } room)
                {
                    Log("Eve of Destruction: no wave yet; clearing the throne room.");
                    await foreach (var mark in bot.Walk(new Point(room.X, room.Y + 18), arriveWithin: 6, until: PortalOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    await foreach (var mark in _services.FightNearby(45, InTheRoom)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    lastFight = Now();
                }
                // Begun, and quiet for 20 s: the wave's stragglers are elsewhere (wave 5's minions followed her to
                // her portal by the entrance and stayed there, and she waited beside the throne with the wave never
                // over): the nearest of them sought out.
                else if (wavesBegun && Now() - lastFight > TimeSpan.FromSeconds(20)
                         && _services.Enemies(bot.Player().Position, 200).Where(InTheRoom)
                             .MinBy(m => bot.Player().Position.DistanceTo(m.Position)) is { } straggler)
                {
                    Log($"Eve of Destruction: no wave for 20 s; after a straggler, {straggler.Class} at {straggler.Position}.");
                    await foreach (var mark in bot.Walk(straggler.Position, arriveWithin: 15, until: PortalOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    await foreach (var mark in _services.FightNearby(30, InTheRoom)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    lastFight = Now();
                }
            }
            // Monsters near: a fight going on only while she does something (any input). None for 8 s, they are
            // out of her reach from here (Baal Subject 1 and his Fallen behind a pillar, given up on: she stood 90 s
            // beside them, then died to them with no input at all; their life, which comes back, said a fight went on).
            else if (_services.InputCount != lastInputs)
            {
                lastInputs = _services.InputCount;
                lastFight = Now();
            }
            else if (Now() - lastFight > TimeSpan.FromSeconds(8)
                     // (Not one she cannot hurt: walking up to it put her among Doom Knights, run2879 08:58; the clearer gets her clear of those.)
                     && _services.Enemies(bot.Player().Position, 30).Where(m => m.Class != MonsterId.BaalThrone && !_services.Acts.Monsters.IsImmune(bot.Player(), m))
                         .OrderBy(m => m.Type == MonsterType.SuperUnique ? 0 : 1)
                         .ThenBy(m => bot.Player().Position.DistanceTo(m.Position)).FirstOrDefault() is { } untouched)
            {
                // (Why the fight passed it by, told: a Doom Knight stood on her for 8 s, never fought, run2875, 07:13:36.)
                var me = bot.Player();
                Log($"Eve of Destruction: no input for 8 s beside {untouched.Class} at {untouched.Position} ({me.Position.DistanceTo(untouched.Position):F0} from her, "
                    + $"{(InTheRoom(untouched) ? "in" : "out of")} the throne room, {(_services.Acts.Monsters.IsImmune(me, untouched) ? "immune to her skills" : "not immune")}, life {untouched.LifePercent}%); up to it.");
                await foreach (var mark in bot.Walk(untouched.Position, arriveWithin: 6, until: PortalOpen)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                await foreach (var mark in _services.FightNearby(20, InTheRoom)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                lastFight = Now();
            }

            // (A look between rounds, ended the moment the waves are over.)
            await clock.UntilAsync(Over, TimeSpan.FromMilliseconds(200), "EveOfDestructionQuest.Run", cancellationToken).ConfigureAwait(false);
        }

        // Levelling: the waves beaten (or the level reached), the loot picked up; his portal is not for her. A new game brings
        // them back.
        if (levelling is not null)
        {
            Log(Over() ? "Eve of Destruction: the waves beaten, for the experience." : "Eve of Destruction: levelled on the waves.");
            await foreach (var mark in bot.PickUp(40)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // The waves beaten, Baal himself tried: past them she is ready for him whatever the place's forecast said
            // (the user, 16 December 2026; she levelled on the waves an hour with his portal open and never went in).
            if (!PortalOpen())
                yield break;
            Log("Eve of Destruction: the waves beaten; through his portal, to try Baal.");
            var through = new StrongBox<bool>();
            await foreach (var mark in bot.UseObject(ObjectId.BaalsPortal, through, until: () => bot.Player().Area == AreaId.WorldstoneChamber)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!through.Value)
                yield break;
            bool BaalNear() => bot.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.BaalCrab);
            await foreach (var mark in bot.Explore(BaalNear)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.KillBoss(m => m.IsEnemy && m.Class == MonsterId.BaalCrab, "Baal", new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            yield break;
        }

        if (!PortalOpen())
            throw new NavigationStuckException("Baal's portal did not open.");
        bot.Proof("the waves beaten");
        // The waves' loot, left lying until now.
        await foreach (var mark in bot.PickUp(40)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var taken = new StrongBox<bool>();
        await foreach (var mark in bot.UseObject(ObjectId.BaalsPortal, taken, until: () => bot.Player().Area == AreaId.WorldstoneChamber)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!taken.Value)
            throw new NavigationStuckException("Could not take Baal's portal.");
        await bot.WaitForAreaAsync(AreaId.WorldstoneChamber, seconds: 20, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
