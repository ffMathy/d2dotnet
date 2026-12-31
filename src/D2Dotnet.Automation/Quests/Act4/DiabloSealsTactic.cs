using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of the architecture's migration: the seals and Diablo of the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim
// into DiabloSealsTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): the five seals
// opened nearest first (QuestSteps.VisitAllPresets, which stage 53 lifted from this loop: the walk within 6, the fight
// within 30, the click until no seal of its class is idle, "<seal> is open." or "did not open.", its lines named
// "Terror's End" as before), at each a second's pause and the seal's boss fought (FightSealBosses verbatim), then Diablo
// waited for at the star, the seal bosses they wait on hunted round the seals, and fought. The bot's calls became the seams'
// (Boss.Fight the FightBoss of ILegacyQuestSteps, TopUpMana ILegacyActQuests'), Bot.Log the quests' logger, Stuck a
// NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same names). Departures, and
// why: the quest holds it and asks it, as the old quest fought its own seals (the BossFighter's chain is asked by KillBoss
// after the walk to the boss, and Diablo is placed nowhere until the seals are open), as for the Act 3 tactics of stage
// 56; the Chaos Sanctuary with no seal fails with the old line, checked before the visit (VisitAllPresets would word it
// its own way). Stage 64: asynchronous (FightAsync is the old Fight, each step and wait awaited, the token passed down).

// (2026-12-14, runs 2653 to 2665: the seals nearest first took them by teleport through the middle, 32 to 47 monsters in
// sight at once, and a seal boss on top of them: driven out or dead within a minute at each. Now a portal at the entrance,
// the way to each side fought clear as a level is for its monsters (FieldMode.Clearing: what is in reach before the next
// hop, half the mana kept), one side at a time, and what is done kept for the way back from town.)

/// <summary>
/// Diablo in the Chaos Sanctuary: a town portal at the entrance, the way fought clear, and the seals a side at a time:
/// Lord De Seis's, the Infector of Souls's, then the Grand Vizier of Chaos's, each side's boss killed before the next;
/// then Diablo, who comes only once they are dead, at the star's centre.
/// </summary>
public sealed class DiabloSealsTactic : IBossTactic
{
    private readonly StepScope _steps = new();

    /// <summary>The five seals of the Chaos Sanctuary.</summary>
    public static readonly IReadOnlyList<ObjectId> Seals =
        [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4, ObjectId.DiabloSeal5];

    // Caller: the seal of the side that brings its boss out (objects.txt's OperateFn: 54, 55 and 56, one for each boss; the two others
    // share 52, the opening alone).
    private sealed record Side(int Boss, string Name, ObjectId Caller, ImmutableArray<ObjectId> Seals)
    {
        /// <summary>Where the boss comes out, by the layout of its seal's preset; null: at the seal.</summary>
        public Lair? Lair { get; init; }
    }

    // Where a seal boss comes out when it is not at its seal: the Sanctuary's seal rooms come in two layouts, told by the
    // seal's preset lying on the line Mark (its x or y); in the first they come at First, else at Second. Lord De Seis comes
    // out well off their seal: kolbot's Diablo.js (getLayout(394, 7773); 7771,5196 or 7798,5186), and d2bs's other
    // Sanctuary scripts have the same. Five tries in the logs watched 5 s within 60 of their seal and never met them.
    private sealed record Lair(int Mark, Point First, Point Second)
    {
        public Point Of(Point seal) => seal.X == Mark || seal.Y == Mark ? First : Second;
    }

    // The seal bosses (superuniques.txt's rows) with their seals (objects.txt's 392 to 396), in the order they are taken:
    // one seal calls Lord De Seis, two the Infector of Souls (the log's: DiabloSeal1 opened, the Infector came) and two the
    // Grand Vizier of Chaos, who is immune to fire from Nightmare on (InTurn).
    private static readonly ImmutableArray<Side> Sides =
    [
        new(37, "Lord De Seis", ObjectId.DiabloSeal3, [ObjectId.DiabloSeal3]) { Lair = new Lair(7773, new Point(7771, 5196), new Point(7798, 5186)) },
        new(36, "the Infector of Souls", ObjectId.DiabloSeal1, [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2]),
        new(38, "the Grand Vizier of Chaos", ObjectId.DiabloSeal5, [ObjectId.DiabloSeal4, ObjectId.DiabloSeal5]),
    ];

    // Back to town for their mercenary twice a game at most: a third time they are not to be had (no gold).
    private const int MostMercenaryTrips = 2;

    // Straight back to a seal boss after a trip to town so many times a game; after that they wait until the other seals are done.
    private const int MostReturns = 3;

    // Below this life no seal that calls a boss is opened: to town to be healed first, so many times a game at most. (At 40%
    // with no healing potion left the character opened the Infector of Souls's and was dead five seconds after, 2026-12-14, 14:08:56.)
    private const int LifeForASeal = 70, MostHealingTrips = 6;

    private readonly QuestServices _services;

    private ChaosSanctuaryProgress Progress => _services.Acts.Sanctuary;

    /// <summary>The seals and Diablo through <paramref name="services"/>.</summary>
    public DiabloSealsTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>
    /// The seals and Diablo through <paramref name="services"/>; with no blink in <paramref name="movement"/>, the character walks off
    /// each seal the character opens before its boss and their guards come out on it.
    /// </summary>
    public DiabloSealsTactic(QuestServices services, IMovement movement)
        : this(services)
    {
        ArgumentNullException.ThrowIfNull(movement);
        _movement = movement;
    }

    private readonly IMovement? _movement;

    // The seal bosses met alive since they were last gone back to.
    private readonly HashSet<int> _met = [];

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>True in the Chaos Sanctuary.</summary>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area == AreaId.ChaosSanctuary;
    }

    /// <summary>
    /// In the Chaos Sanctuary: the seals opened and their bosses fought, then the boss the context tells (Diablo) waited
    /// for and fought; true when they were killed.
    /// </summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        return Progress.DiabloDead = await FightCore(context, cancellationToken).ConfigureAwait(false);
    }


    private async Task<bool> FightCore(BossContext context, CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        if (!Seals.Any(s => bot.PresetPosition(s) is not null))
            throw new NavigationStuckException("The Chaos Sanctuary places no seals.");
        var star = bot.PresetPosition(ObjectId.DiabloStartPoint) ?? Seals.Select(s => bot.PresetPosition(s)).OfType<Point>().First();
        await _steps.MarkAsync("a town portal at the Chaos Sanctuary's entrance", cancellationToken).ConfigureAwait(false);
        await bot.OpenPortalHereAsync(cancellationToken).ConfigureAwait(false);
        var field = bot.Acts.Field;
        if (field is not null)
            // (Nothing but the seals' three is needed there: Nightmare's Doom Knights are immune to fire, the Venom Lords and
            // Storm Casters resist three quarters of it, and stopping for them is what drove them out.)
            field.Clearing = field.Passing = true;
        try
        {
            // (The seals' sides: the walks to them and their fights shown under the boss's task.)
            await TakeSides(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (field is not null)
                field.Clearing = field.Passing = false;
        }

        bot.Proof("the seals open");
        bool DiabloNear() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m));
        // Diablo lying dead: killed while the character was in town (by their mercenary, or the arrows on their way), so no fight of theirs
        // saw it. (Down to 3 % at 13:43:15, the character went home; back at 13:43:42 they died in 0.3 s, and the character waited and hunted the
        // seals for a Diablo who never came for 14 minutes, out of the game, the kill to do again; run3780, 21 December 2026.)
        // (Or killed earlier in this game, their corpse no longer read: killed on the way round the seals, then waited for at the
        // star 4 minutes; run3782, 14:21.)
        bool DiabloDead() => bot.Acts.KilledHere(AreaId.ChaosSanctuary, MonsterId.Diablo) || bot.ReadCorpses().Any(m => m.Class == MonsterId.Diablo);
        async Task WaitForDiablo(CancellationToken cancellationToken)
        {
            // Mana up before they come (the character met them at 2%, after the teleports round the seals: one cast, then running).
            await _steps.MarkAsync("waiting for Diablo at the star", cancellationToken).ConfigureAwait(false);
            await _services.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            // By teleport to a spot beside the star, not onto it: Diablo comes up on it. (They came up 2 steps from the character: 95 % to 29 % life in half a
            // second of their lightning, and out of the game with all five seals open and Diablo at 57 %; run4042 00:07:30, 25 December 2026.)
            var spot = _movement?.Can(MobilityKind.Blink, new MoveContext(bot.Player())) == true ? BesideTheStar(star) : null;
            await bot.WalkAsync(spot ?? star, arriveWithin: spot is null ? 10 : 1, until: () => DiabloNear() || DiabloDead(), what: "the pentagram", cancellationToken: cancellationToken).ConfigureAwait(false);
            // (The way out opened while the character waits for them, not under their first blows.)
            if (!DiabloNear() && !DiabloDead())
                await bot.OpenPortalHereAsync(cancellationToken).ConfigureAwait(false);
            var waitUntil = clock.Time.GetUtcNow().AddSeconds(20);
            while (!DiabloNear() && !DiabloDead() && clock.Time.GetUtcNow() < waitUntil)
            {
                await bot.FightNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
                // (Half a second between fights, ended the moment they are near: before, the half second ran out first.)
                await clock.UntilAsync(() => DiabloNear() || DiabloDead(), TimeSpan.FromMilliseconds(500), "TerrorsEndQuest.WaitForDiablo", cancellationToken).ConfigureAwait(false);
            }
        }

        // Diablo comes only once the three seal bosses are dead. One not met at its seal (Lord De Seis comes out
        // later and further off than the others: three tries in a row waited for Diablo in vain, De Seis alive) is
        // hunted round the seals, and Diablo waited for again.
        for (var hunt = 0; ; hunt++)
        {
            if (!DiabloNear() && DiabloDead())
            {
                Log("Diablo lies dead already.");
                bot.Proof("Diablo killed");
                // (Hell's Diablo came out while the character still fought others at the star, fell to that fight, and all of their drop was left lying: the character went straight
                // to Tyrael; run4597 15:05:14-15:06:44, 31 December 2026.)
                var body = bot.ReadCorpses().Concat(bot.ReadMonsters()).FirstOrDefault(m => m.Class == MonsterId.Diablo);
                await bot.BossLoot.TakeAsync(new OwedDrop(context.Name, AreaId.ChaosSanctuary, body?.Position ?? star), body?.Id, cancellationToken).ConfigureAwait(false);
                return true;
            }

            await WaitForDiablo(cancellationToken).ConfigureAwait(false);
            if (DiabloNear())
                break;
            if (DiabloDead())
                continue;
            if (hunt >= 2)
                throw new NavigationStuckException("Diablo did not come (a seal boss still alive?).");
            Log("Diablo did not come: hunting the seal bosses still alive round the seals.");
            // (Those not seen dead; all of them when every one is thought to be.)
            var missing = Sides.Where(s => !Progress.Dead.Contains(s.Boss)).SelectMany(s => s.Seals).ToList();
            if (missing.Count == 0)
                Progress.Dead.Clear();
            var seals = missing.Count > 0 ? missing : [.. Seals];
            var spots = seals.Select(s => bot.PresetPosition(s)).OfType<Point>().ToList();
            await HuntAsync(spots, null, cancellationToken).ConfigureAwait(false);
        }

        return await bot.KillBossAsync(m => m.IsEnemy && context.IsBoss(m), context.Name, cancellationToken).ConfigureAwait(false);
    }

    // How far beside the star Diablo is waited for: within the reach of a cast that takes a share of their life (Static Field's is 5 and 1 more for each
    // level after the first, skills.txt), and out of the first blows.
    private const int BesideStar = 7;

    // The spot so far from the star, a clear line to it, nearest to where the character is.
    private Point? BesideTheStar(Point star)
    {
        var (grid, at) = (_services.Grid.GridHere(), _services.Player().Position);
        return Enumerable.Range(0, 16).Select(i => 2 * Math.PI * i / 16)
            .Select(a => new Point(star.X + (int)Math.Round(BesideStar * Math.Cos(a)), star.Y + (int)Math.Round(BesideStar * Math.Sin(a))))
            .Where(p => grid.IsWalkable(p) && grid.IsLineClear(p, star))
            .OrderBy(p => p.DistanceTo(at)).Select(p => (Point?)p).FirstOrDefault();
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // The sides in the order they are taken: one whose boss was left alive, then, while the mercenary is with the character or can still be fetched before any seal is open, the one whose boss only they can hurt.
    // (Last of the three, it cost their price again each time: dead 6 s into Lord De Seis's fight, whom the character kills without them, 19,500 gold farmed for
    // the Grand Vizier of Chaos, the mana and the potions of the two others gone; run4052 and run4053, 25 December 2026. The seals' order is free, and a walkthrough
    // begins with the west side, the Grand Vizier's: gfinityesports.com's "Terror's End Walkthrough", gamerguides.com's "Diablo" boss run.)
    private IReadOnlyList<Side> InTurn()
    {
        var bot = _services;
        var beside = bot.Profile.Immunity.Mercenary && bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0);
        var first = beside || (bot.Profile.Immunity.Mercenary && Progress.Open.Count == 0 && Progress.MercenaryTrips < MostMercenaryTrips);
        return [.. Sides.OrderBy(s => Progress.Alive.Contains(s.Boss) ? 0 : first && !Progress.Dead.Contains(s.Boss) && ImmuneToCharacter(s.Boss) ? 1 : 2)];
    }

    /// <summary>Asks the town for the mercenary when they are dead and the first seal boss to be called is one only they can hurt.</summary>
    // (Out to the Sanctuary first, and home again for them, 40 s for nothing at each new game: "the mercenary stays dead for now" with 41,554 gold at 03:36:57, back in town
    // for them at 03:37:40; run4056, 25 December 2026.)
    internal void BeforeTown()
    {
        // (Not known to be dead yet as a run starts, before the town has looked: "stays dead for now" once more, and the gold farmed for potions alone; run4058
        // 03:54:18, 25 December 2026.)
        if (_services.Acts.Mercenary is { MercenaryDead: not false } them && !_services.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0) && _services.Profile.Immunity.Mercenary && Progress.MercenaryTrips < MostMercenaryTrips
            && InTurn().FirstOrDefault(s => !Progress.Dead.Contains(s.Boss)) is { } next && ImmuneToCharacter(next.Boss))
            (them.NeededAgainstImmunes, them.BossNeedsThem, them.NextPricedToo) = (true, true, Progress.Open.Count == 0);
    }

    // The three sides one after the other, then back to each boss a fight ended with alive, twice at most.
    private async Task TakeSides(CancellationToken cancellationToken)
    {
        var bot = _services;
        var turns = InTurn();
        // (Fetched before any seal is open, not after two bosses: nothing is lost by the trip yet.)
        if (Progress.Open.Count == 0 && Progress.Alive.Count == 0 && bot.Profile.Immunity.Mercenary && ImmuneToCharacter(turns[0].Boss))
            await ReadyForAsync(turns[0], cancellationToken).ConfigureAwait(false);
        foreach (var side in turns)
        {
            NoteTheDead();
            CountAnew(side);
            // Their fight ended for a trip to town (the mercenary, potions): back to them first, before another seal lets more out. (Home for the
            // mercenary with Lord De Seis next, the character went on to the Infector's seals, 17 to 28 about, all healing potions drunk; then De Seis
            // came after them: 46 % of their life left as the character fled at 7 %; run4040 23:34:08-23:35:38, 24 December 2026.)
            if (Progress.Alive.Contains(side.Boss) && (Progress.Returns.TryGetValue(side.Boss, out var made) ? made : 0) is var returns && returns < MostReturns)
            {
                Progress.Returns[side.Boss] = returns + 1;
                Log($"{Titled(side.Name)} was left alive for the trip to town: back to them before the next seal.");
                await _steps.MarkAsync($"back to {side.Name}", cancellationToken).ConfigureAwait(false);
                await ReadyForAsync(side, cancellationToken).ConfigureAwait(false);
                await HuntAsync(SpotsOf(side), side, cancellationToken).ConfigureAwait(false);
            }

            var shut = side.Seals.Where(s => !Progress.Open.Contains(s) && bot.PresetPosition(s) is not null).ToList();
            if (shut.Count == 0)
            {
                // (Opened before a trip to town, and its boss not met: they wait there.)
                if (!Progress.Dead.Contains(side.Boss) && !Progress.Alive.Contains(side.Boss))
                {
                    await _steps.MarkAsync($"hunting {side.Name} by their seals", cancellationToken).ConfigureAwait(false);
                    await HuntAsync(SpotsOf(side), side, cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            await new QuestSteps(bot, "Terror's End")
                .VisitAllPresets(shut, async (seal, ct) =>
                {
                    // (Only one seen open: one never clicked was noted as open, and Diablo cannot come in that game; run3921 14:22:23.)
                    if (bot.ReadObjects().Any(x => x.Class == seal && x.Mode == 0))
                        throw new NavigationStuckException($"{seal} did not open.");
                    Progress.Open.Add(seal);
                    // (Nobody comes out at the seal that calls none: on at once. DiabloSeal2 was stepped off, a portal opened and its boss
                    // watched for 5 s, 37 times in the logs up to run3874, and not one came.)
                    if (seal == side.Caller)
                    {
                        await OffTheSealAsync(seal, ct).ConfigureAwait(false);
                        await FightSealBossesAsync(ct).ConfigureAwait(false);
                    }

                    // (Not met at their seal: where they come out.)
                    if (seal == side.Caller && side.Lair is { } lair && !Progress.Dead.Contains(side.Boss) && !Progress.Alive.Contains(side.Boss)
                        && bot.PresetPosition(seal) is { } at)
                    {
                        Log($"{Titled(side.Name)} did not come to their seal: to where they come out.");
                        await HuntAsync([lair.Of(at)], side, ct).ConfigureAwait(false);
                    }

                    if (!Progress.Dead.Contains(side.Boss) && shut.Any(s => !Progress.Open.Contains(s)))
                        HealedFor(side);
                }, new VisitOptions
                {
                    CallsABossAt = at => side.Lair is { } lair ? [lair.Of(at)] : [],
                    StopsFor = () => OnlyTheirBlastsHurt() is not null,
                    WhenMet = async ct =>
                    {
                        if (OnlyTheirBlastsHurt() is not { SuperUniqueId: { } id } boss)
                            return;
                        Progress.Meetings[id] = Progress.Meetings.GetValueOrDefault(id) + 1;
                        Log($"{Titled(Sides.First(s => s.Boss == id).Name)} is {bot.Player().Position.DistanceTo(boss.Position):F0} off, and only the blasts of the dead hurt it: fought now, while its guards live to be blown up.");
                        await FightSealBossesAsync(ct, Sides.First(s => s.Boss == id)).ConfigureAwait(false);
                    },
                    // (Beside the seal that calls them, not before the walk to the side: the packs on the way and round its other seal
                    // cost mana and life of their own. The Infector of Souls was called at 30 % mana, 17 s of their fight went by with
                    // two attacks made, and the character died; run3921 14:19:08-14:19:29, 23 December 2026.)
                    BeforeOpening = async (seal, ct) =>
                    {
                        if (seal != side.Caller)
                            return;
                        await _steps.MarkAsync($"getting ready for {side.Name}", ct).ConfigureAwait(false);
                        await ReadyForAsync(side, ct).ConfigureAwait(false);
                    },
                })
                .RunAsync(cancellationToken).ConfigureAwait(false);
        }

        NoteTheDead();
        // (In turn, each twice: with the Infector of Souls not found, the Grand Vizier, 4 % of their life left, was not gone to at all; run4049
        // 02:01:04-02:01:16, 25 December 2026.)
        var hunts = new Dictionary<int, int>();
        while (Sides.Where(s => Progress.Alive.Contains(s.Boss)).MinBy(s => hunts.GetValueOrDefault(s.Boss)) is { } alive)
        {
            hunts[alive.Boss] = hunts.GetValueOrDefault(alive.Boss) + 1;
            if (hunts[alive.Boss] > 2)
                throw new NavigationStuckException($"{Titled(alive.Name)} is still alive: Diablo does not come while they are.");
            Log($"{Titled(alive.Name)} is still alive: back to them before Diablo.");
            await _steps.MarkAsync($"back to {alive.Name} before Diablo", cancellationToken).ConfigureAwait(false);
            await ReadyForAsync(alive, cancellationToken).ConfigureAwait(false);
            _met.Remove(alive.Boss);
            await HuntAsync(SpotsOf(alive), alive, cancellationToken).ConfigureAwait(false);
            NoteTheDead();
            // (Nowhere they could be: dead unseen, or gone off. Whether Diablo comes tells which, at the star, and they are looked for again when Diablo does not.
            // Six tries went on Lord De Seis, all five seals open, with nobody going to see; run4164 12:06:45-12:13:40, 26 December 2026.)
            if (!_met.Contains(alive.Boss) && Progress.Alive.Remove(alive.Boss))
                Log($"{Titled(alive.Name)} is nowhere to be found: to the star, to see whether Diablo comes.");
        }

        // (Diablo can be hurt without them: no gold is farmed for them while Diablo waits.)
        if (_services.Acts.Mercenary is { } them)
            (them.NeededAgainstImmunes, them.BossNeedsThem, them.KeptForImmune) = (false, false, false);
    }

    // Those killed in any fight of theirs (on the way, beside another seal), or lying dead in sight (their mercenary's kill), are dead:
    // not only those whose own fight here saw it.
    private void NoteTheDead()
    {
        var corpses = _services.ReadCorpses();
        foreach (var side in Sides.Where(s => !Progress.Dead.Contains(s.Boss)
                                              && (_services.Acts.SuperUniqueKilled(s.Boss) || corpses.Any(c => c.SuperUniqueId == s.Boss))))
        {
            Progress.Alive.Remove(side.Boss);
            Progress.Dead.Add(side.Boss);
            Log($"{Titled(side.Name)} is dead: killed on the way.");
        }
    }

    // Where a side's boss is looked for: where it was last seen, first of all, its seals, and where they come out.
    // (The Infector of Souls, 5 % of their life left, was looked for by their seals alone three times over; the fight had ended 100 off; run4049
    // 01:49:38, 01:57:10 and 01:57:29, 25 December 2026.)
    private List<Point> SpotsOf(Side side) =>
    [
        .. Progress.Seen.TryGetValue(side.Boss, out var seen) ? [seen] : Array.Empty<Point>(),
        .. side.Seals.Select(s => _services.PresetPosition(s)).OfType<Point>(),
        .. side.Lair is { } lair ? side.Seals.Select(s => _services.PresetPosition(s)).OfType<Point>().Select(lair.Of) : [],
    ];

    private static string Titled(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    // Less life left on the boss than when the trips for them were counted last: they get somewhere, and are counted anew.
    // (The Grand Vizier of Chaos went from 84 % to 21 % to 4 % over the mercenary's two trips, and a third would not have been made; run4049 02:00:56,
    // 25 December 2026.)
    private void CountAnew(Side side)
    {
        if (!Progress.LifeLeft.TryGetValue(side.Boss, out var left) || left >= (Progress.LifeCounted.TryGetValue(side.Boss, out var then) ? then : 100))
            return;
        Progress.LifeCounted[side.Boss] = left;
        Progress.Returns.Remove(side.Boss);
        Progress.MercenaryTrips = 0;
    }

    // Before a side: their mana up, and their mercenary alive when only they can hurt its boss.
    private async Task ReadyForAsync(Side side, CancellationToken cancellationToken)
    {
        var bot = _services;
        CountAnew(side);
        // (Their price is not spent on this side's boss with one ahead that only they can hurt.)
        if (bot.Acts.Mercenary is { } dear)
            dear.KeptForImmune = bot.Profile.Immunity.Mercenary && Sides.Any(s => s.Boss != side.Boss && !Progress.Dead.Contains(s.Boss) && ImmuneToCharacter(s.Boss));
        HealedFor(side);
        // (The mercenary first: the trip for them fills the potions too. The other way round it was two trips, and the first one's potions left 1,098 gold of
        // the price; run4055 03:18:19-03:18:48, 25 December 2026.)
        await MercenaryForAsync(side, cancellationToken).ConfigureAwait(false);
        await bot.ManaUpForAsync(side.Name, cancellationToken).ConfigureAwait(false);
    }

    // Only the mercenary can hurt the side's boss, and none is alive beside the character.
    private bool AloneAgainst(Side side) =>
        _services.Profile.Immunity.Mercenary && ImmuneToCharacter(side.Boss) && !_services.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0);

    // To town for the mercenary when only they can hurt the side's boss and they are dead or gone.
    private async Task MercenaryForAsync(Side side, CancellationToken cancellationToken)
    {
        var bot = _services;
        if (!bot.Profile.Immunity.Mercenary || !ImmuneToCharacter(side.Boss) || Progress.HurtByTheDead.Contains(side.Boss))
            return;
        bool Beside() => bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0);
        // (They come after the character a moment later than the hop; one known to be dead does not.)
        if (Beside() || (bot.Acts.Mercenary?.MercenaryDead != true
                         && await bot.Clock.UntilAsync(Beside, TimeSpan.FromSeconds(3), "TerrorsEndQuest.TheMercenaryBeside", cancellationToken).ConfigureAwait(false)))
            return;
        if (Progress.MercenaryTrips >= MostMercenaryTrips)
        {
            Log($"Only a mercenary can hurt {side.Name}, and the character has none: on without them.");
            return;
        }

        Progress.MercenaryTrips++;
        // (The town weighs a dead one by their last life, unless told that they are needed: two trips home in half a minute, "the mercenary
        // stays dead for now: they lived less than 10 minutes" with 5,493 gold and 2,430 of their price, and the Vizier fought without
        // them; run4002 13:30:50-13:31:43, 24 December 2026.)
        if (bot.Acts.Mercenary is { } them)
            (them.NeededAgainstImmunes, them.BossNeedsThem) = (true, true);
        throw new NeedTownException($"Only their mercenary can hurt {side.Name}, and they are not with them: to town for them.");
    }

    // Hurt, the character is healed in town before the seal that calls them; the portal at the entrance stands for it.
    private void HealedFor(Side side)
    {
        if (_services.Player().LifePercent is not (< LifeForASeal and var life) || Progress.HealingTrips >= MostHealingTrips)
            return;
        Progress.HealingTrips++;
        throw new NeedTownException($"{life}% life, too little for {side.Name}: healed in town before their seal is opened.");
    }

    /// <summary>The seals that bring a boss out.</summary>
    internal static IReadOnlyList<ObjectId> Callers => [.. Sides.Select(s => s.Caller)];

    /// <summary>A seal boss none of their attacks hurt is not fought when immune to lightning as well, or with a crowd of guards none of them hurts either.</summary>
    // (Fire enchanted, Lord De Seis and all six of their Doom Knights were left to the mercenary: from 76 % to dead within two seconds,
    // run4039 23:23:10, 24 December 2026.)
    internal static bool NotToFight(bool immuneToCharacter, int lightningResisted, int immuneGuards) =>
        immuneToCharacter && (lightningResisted >= 100 || immuneGuards >= Combat.LeadOff.AtLeast);

    // Whether none of their attacks hurts the super unique of this row: as it was met in this game, or by the game's tables (they are not there yet).
    private bool ImmuneToCharacter(int boss)
    {
        if (Progress.Immune.Contains(boss))
            return true;
        var data = _services.Data;
        return data.SuperUniques.Find(boss) is { } unique && data.Monsters.FirstOrDefault(m => m.Code == unique.MonsterCode) is { } kind
            && _services.Acts.Monsters.IsImmuneAnywhere(_services.Player(), new Monster
            {
                Class = kind.Id,
                Type = MonsterType.SuperUnique,
                SuperUniqueId = boss,
                Mods = [.. new[] { unique.Mods.First, unique.Mods.Second, unique.Mods.Third }.Where(m => m != 0)],
            });
    }

    // On foot, off the seal just opened before its boss's pack comes out on it: the nearest spot the character walks to that is
    // OffTheSeal from it. (Sereth, a Javazon on foot, stood 1.5 s at DiabloSeal1 waiting for the Infector of Souls, and their nine
    // Venom Lords came out round them: 100% to 33% in 9 s and out of the game, four tries running, run3762-3763 03:25 and
    // 05:20, 21 December 2026. The guides: their minions block their way back, keep it open, Ranged builds fight them from afar:
    // theamazonbasin.com's Terror's End, maxroll.gg's Chaos Sanctuary guide.) With a blink the fight's own step back hops.
    private async Task OffTheSealAsync(ObjectId seal, CancellationToken cancellationToken)
    {
        var bot = _services;
        if (_movement is null || bot.PresetPosition(seal) is not { } at || _movement.Can(MobilityKind.Blink, new MoveContext(bot.Player())))
            return;
        var me = bot.Player().Position;
        if (me.DistanceTo(at) >= OffTheSeal)
            return;
        var grid = bot.Grid.GridHere();
        // Beside their own town portal when one stands near, off the seal: the way to town is then a step, and the flight from
        // their pack a trip home and back in the same game, the seals still open. (Run3770 08:34:10: 14 off the seal, their
        // portal too far once their Venom Lords were round them, and out of the game with two seals open, the third try running.)
        var name = bot.Player().Name;
        var portal = bot.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Owner == name && o.Position.DistanceTo(at) >= OffTheSeal
                                                  && o.Position.DistanceTo(me) <= ToOwnPortal).MinBy(o => o.Position.DistanceTo(me));
        // First of all, for a build that blows up the dead: where they lie between the character and the seal, so the first blast
        // comes as the pack walks over them. (Osmund opened DiabloSeal1 with five dead beside it, walked away from them, and had no
        // blast until a Venom Lord was dead, 10 s into the fight: driven out by the other seven, run3923 14:51:36, 23 December 2026.)
        var dead = bot.Acts.CorpsesReady(bot.Player());
        if (AmongTheDead(dead) is { } heart
            && grid.FindPathTo(me, p => BehindTheDead(p, heart, at), maxLength: ToTheDead) is { Count: > 0 } toTheDead)
        {
            Log($"Off {seal} before its boss comes out on it: {toTheDead.Count - 1} steps, the dead between them and it ({dead.Count(p => p.DistanceTo(heart) <= OneBlast)} to blow up).");
            await WaitOffTheSealAsync(at, toTheDead[^1], open: portal is null || portal.Position.DistanceTo(toTheDead[^1]) > OffTheSeal, cancellationToken).ConfigureAwait(false);
            return;
        }

        var way = portal is not null ? grid.FindPathTo(me, p => p.DistanceTo(portal.Position) <= 2, maxLength: 2 * ToOwnPortal) : null;
        if (way is not { Count: > 1 })
            way = grid.FindPathTo(me, p => p.DistanceTo(at) >= OffTheSeal, maxLength: 2 * OffTheSeal);
        if (way is not { Count: > 1 })
            return;
        Log(portal is not null && way[^1].DistanceTo(portal.Position) <= 2
            ? $"Off {seal} before its boss comes out on it: {way.Count - 1} steps back, to their town portal."
            : $"Off {seal} before its boss comes out on it: {way.Count - 1} steps back.");
        await WaitOffTheSealAsync(at, way[^1], open: portal is null, cancellationToken).ConfigureAwait(false);
    }

    // To the spot the character waits for a seal's boss at, unless the boss is on them first; there, a town portal when none stands near.
    private async Task WaitOffTheSealAsync(Point seal, Point spot, bool open, CancellationToken cancellationToken)
    {
        var bot = _services;
        await bot.WalkAsync(spot, arriveWithin: 2, until: () => SealBossInSight() is { } boss && boss.Position.DistanceTo(bot.Player().Position) < OffTheSeal / 2,
            what: "away from the seal", cancellationToken: cancellationToken).ConfigureAwait(false);
        // None near: one opened where the character waits, before their pack is on them.
        if (open && (SealBossInSight() is not { } boss || boss.Position.DistanceTo(bot.Player().Position) >= OffTheSeal))
            await bot.OpenPortalHereAsync(cancellationToken).ConfigureAwait(false);
        // Then a trapper's traps, between the character and the seal: the pack comes out into them.
        if (bot.Acts.Precast is { } precast)
            await precast.LayTrapsAsync(seal, "by the seal before its boss comes out", () => SealBossInSight() is { } near && near.Position.DistanceTo(bot.Player().Position) < OffTheSeal / 2,
                cancellationToken).ConfigureAwait(false);
    }

    // The dead with the most others in one blast of them, when enough lie there to wait behind.
    internal static Point? AmongTheDead(IReadOnlyList<Point> dead) =>
        dead.Count == 0 || dead.MaxBy(p => dead.Count(o => o.DistanceTo(p) <= OneBlast)) is var heart && dead.Count(o => o.DistanceTo(heart) <= OneBlast) < EnoughDead
            ? null
            : heart;

    // A spot with the dead between it and the seal: off the seal, a few steps behind them, within a cast of them.
    internal static bool BehindTheDead(Point spot, Point heart, Point seal) =>
        spot.DistanceTo(seal) >= OffTheSeal && spot.DistanceTo(heart) is >= 7 and <= 13 && spot.DistanceTo(seal) >= heart.DistanceTo(seal) + 5;

    // The dead counted together (about a blast's reach round one of them), and how many make a spot worth waiting behind.
    private const int OneBlast = 8, EnoughDead = 2;

    // How far the character walks to the dead: no farther than is done before the pack is out.
    private const int ToTheDead = 40;

    // How far from a seal the character waits for its boss on foot: beyond a Venom Lord's reach as their pack comes out.
    private const int OffTheSeal = 14;

    // How far the character walks back from a seal to wait beside their own town portal: a walk done before their pack comes out.
    private const int ToOwnPortal = 60;

    // Round the spots, the nearest next, for the seal bosses about them: until the one of the side looked for is dead (null: every spot).
    // (Lord De Seis dead at the first spot, the next one was walked to and watched for 5 s all the same, Diablo's way open;
    // run3880 22:37:38-22:37:49, 22 December 2026.)
    private async Task HuntAsync(List<Point> spots, Side? lookedFor, CancellationToken cancellationToken)
    {
        var bot = _services;
        while (spots.Count > 0)
        {
            var here = bot.Player().Position;
            var spot = lookedFor is not null && Progress.Seen.TryGetValue(lookedFor.Boss, out var seen) && spots.Contains(seen) ? seen : spots.MinBy(p => here.DistanceTo(p));
            spots.Remove(spot);
            await bot.WalkAsync(spot, arriveWithin: 8, until: () => SealBossInSight(lookedFor) is not null, what: "a seal", cancellationToken: cancellationToken).ConfigureAwait(false);
            // A seal here still shut (one never clicked holds its boss back, and Diablo with them): opened now.
            if (bot.ReadObjects().FirstOrDefault(o => Seals.Contains(o.Class) && o.Mode == 0 && o.Position.DistanceTo(spot) <= 10) is { } shut)
            {
                Log($"{shut.Class} is still shut: opening it.");
                await bot.UseObjectAsync(shut.Class, until: () => !bot.ReadObjects().Any(o => o.Class == shut.Class && o.Mode == 0), cancellationToken: cancellationToken).ConfigureAwait(false);
                // (Noted, or the character comes back to open it again: DiabloSeal2, run4049 01:45:35-01:46:32, 25 December 2026.)
                if (bot.ReadObjects().Any(o => o.Class == shut.Class && o.Mode != 0))
                    Progress.Open.Add(shut.Class);
            }

            await FightSealBossesAsync(cancellationToken, lookedFor).ConfigureAwait(false);
            if (lookedFor is null)
                continue;
            NoteTheDead();
            if (Progress.Dead.Contains(lookedFor.Boss) || (Progress.Alive.Contains(lookedFor.Boss) && AloneAgainst(lookedFor)))
                return;
        }
    }

    // One only a mercenary can hurt, none of theirs alive, while another is looked for: left be.
    // (Both hunts for the Infector of Souls went on the Grand Vizier standing 2 off, the mercenary dead, and Diablo's way stayed shut; run4002
    // 13:33 and run4004 13:59:38-14:00:23, 24 December 2026.)
    private bool LeftBe(Monster boss, Side? lookedFor) =>
        lookedFor is not null && boss.SuperUniqueId is { } id && id != lookedFor.Boss
        && !_services.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0) && _services.Acts.Monsters.IsImmuneAnywhere(_services.Player(), boss);

    // How near a seal boss only the blasts of the dead hurt is fought at once on the way elsewhere, and how often a game: a fight that ends otherwise is not begun again without end.
    private const int BlastsFrom = 30, MostMeetings = 4;

    // A seal boss about whom nothing but the blasts of the dead hurts, with something to blow up beside it.
    // (The Grand Vizier stood 10 to 17 off for ten minutes while the guards were fought as whoever stands along the way to DiabloSeal4; when the boss's turn came no dead were left, and the
    // game was, the two others dead; run4512 11:45:10-11:55:51, 30 December 2026.)
    private Monster? OnlyTheirBlastsHurt()
    {
        var bot = _services;
        if (bot.Acts.ByTheDead is not { } blasts || SealBossInSight() is not { SuperUniqueId: { } id } boss || Progress.Meetings.GetValueOrDefault(id) >= MostMeetings)
            return null;
        var me = bot.Player();
        return me.Position.DistanceTo(boss.Position) <= BlastsFrom && bot.Acts.Monsters.IsImmuneAnywhere(me, boss) && blasts.CanFight(me, boss) && blasts.HasDead(me, boss) ? boss : null;
    }

    // The nearest seal boss alive within 60.
    private Monster? SealBossInSight(Side? lookedFor = null)
    {
        var bot = _services;
        var here = bot.Player().Position;
        return bot.ReadMonsters().Where(m => m.IsEnemy && m.LifePercent > 0 && here.DistanceTo(m.Position) <= 60
                                             && (m.SuperUniqueId is { } id ? Sides.Any(s => s.Boss == id) : m.Type == MonsterType.SuperUnique)
                                             && !LeftBe(m, lookedFor))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    // A seal boss alive anywhere the game holds units for them, however far.
    private Monster? SealBossLoaded(Side? lookedFor = null)
    {
        var here = _services.Player().Position;
        return _services.ReadMonsters().Where(m => m.IsEnemy && m.LifePercent > 0 && m.SuperUniqueId is { } id && Sides.Any(s => s.Boss == id) && !LeftBe(m, lookedFor))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    // Always true: where a seal boss is, noted at each look at it, as its fight may end for a trip to town.
    /// <summary>Whether a boss no longer seen, no body of theirs seen either, is only out of sight: so much life was not lost between two looks.</summary>
    /// <param name="lifeLeft">Its life when last seen, in percent.</param>
    internal static bool OnlyOutOfSight(int lifeLeft) => lifeLeft > 35;

    private bool Noted(Monster boss)
    {
        if (boss.SuperUniqueId is { } id && boss.LifePercent > 0)
        {
            _met.Add(id);
            Progress.Seen[id] = boss.Position;
            Progress.LifeLeft[id] = boss.LifePercent ?? 100;
            // Its life come back while nobody was there: what the next trips get off it is counted from there. (The Grand Vizier of Chaos, 2 % when last counted, back at
            // 93 % and fought down to 61 %: "on without them" to Lord De Seis, and dead there; run4060 05:11:10, 25 December 2026.)
            if (Progress.LifeCounted.TryGetValue(id, out var counted) && counted < boss.LifePercent)
                Progress.LifeCounted[id] = boss.LifePercent.Value;
            if (boss.LifePercent < 100)
                Progress.HurtSeenAt = _services.Clock.Time.GetUtcNow().UtcDateTime;
        }

        return true;
    }

    // The boss a seal calls (with its minions) fought until none is in sight. It comes a moment after the seal opens,
    // sometimes well off it: watched for up to 5 s, within 60 (one second within 45 missed Lord De Seis).
    private async Task FightSealBossesAsync(CancellationToken cancellationToken, Side? lookedFor = null)
    {
        var bot = _services;
        var clock = _services.Clock;
        var started = clock.Time.GetUtcNow();
        var watchUntil = started.AddSeconds(5);
        for (var round = 0; round < 6; round++)
        {
            Monster? boss;
            while ((boss = SealBossInSight(lookedFor)) is null && round == 0 && clock.Time.GetUtcNow() < watchUntil)
            {
                // A seal boss the game has already put down anywhere in the rooms it holds: to them at once, the watch over. Where
                // and when they came is logged, for the spots they come out at by the game's own placing (kolbot's fixed points
                // missed Lord De Seis five times, and the watch at their seal cost 5 to 7 s).
                if (SealBossLoaded(lookedFor) is { } far)
                {
                    var here = bot.Player().Position;
                    Log($"{Titled(Sides.FirstOrDefault(s => s.Boss == far.SuperUniqueId)?.Name ?? far.Class.ToString())} came out at {far.Position.X},{far.Position.Y}, "
                        + $"{here.DistanceTo(far.Position):F0} from them, {(clock.Time.GetUtcNow() - started).TotalMilliseconds:F0} ms after the watch began: to them.");
                    await bot.WalkAsync(far.Position, arriveWithin: 30, until: () => SealBossInSight(lookedFor) is not null, what: Sides.FirstOrDefault(s => s.Boss == far.SuperUniqueId)?.Name ?? bot.NameOf(far.Class), cancellationToken: cancellationToken).ConfigureAwait(false);
                    watchUntil = clock.Time.GetUtcNow().AddSeconds(2);
                    continue;
                }

                await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
                // (A look between fights, ended the moment a seal boss is loaded.)
                await clock.UntilAsync(() => SealBossLoaded(lookedFor) is not null, TimeSpan.FromMilliseconds(100), "TerrorsEndQuest.FightSealBosses", cancellationToken).ConfigureAwait(false);
            }

            if (boss is null)
                return;
            var name = Sides.FirstOrDefault(s => s.Boss == boss.SuperUniqueId)?.Name ?? boss.Class.ToString();
            // (One none of their attacks hurts and immune to lightning too, which Static Field could take down to its floor
            // only: not fought, a new game gives them other modifiers. The coordinator's condition for the try of 15 December 2026.)
            var monsters = _services.Acts.Monsters;
            // (Not when it is so in every game: a new game would bring it back the same, and their mercenary is all there is.)
            var me = bot.Player();
            var byTheDead = _services.Acts.ByTheDead is { } blasts && blasts.CanFight(me, boss) && blasts.HasDead(me, boss);
            if (monsters.IsImmuneAnywhere(me, boss) && !byTheDead && NotToFight(true, monsters.Resistance(me, boss, StatId.LightningResist),
                    monsters.Enemies(boss.Position, 25).Count(m => m.Id != boss.Id && monsters.IsImmune(me, m)))
                // (Nor with another seal boss dead in this game: a new one brings those back too. The Infector of Souls, resistant to magic, was met with the
                // two others dead; run4059 04:23:37, 25 December 2026.)
                && !monsters.IsImmuneEveryGame(bot.Player(), boss) && Progress.Dead.Count == 0)
                throw new TooDangerousException($"{Titled(name)} is immune to all the character casts, their guards or lightning too: a new game for other modifiers.");
            Log($"{Titled(name)} is {bot.Player().Position.DistanceTo(boss.Position):F0} away: fighting them.");
            // (Still alive when a fight of them ends otherwise, a trip to town among it: kept so until they are seen dead.)
            if (boss.SuperUniqueId is { } id)
            {
                Progress.Alive.Add(id);
                Noted(boss);
                // (Its modifiers of this game leave it to the mercenary: fetched first when they are dead. Fought alone, 82 % to 36 % life in 2 s and out of the game,
                // the two others' deaths gone with it; run4059 04:23:37-04:23:40.)
                if (byTheDead)
                    Progress.HurtByTheDead.Add(id);
                else
                    Progress.HurtByTheDead.Remove(id);
                if (monsters.IsImmuneAnywhere(bot.Player(), boss) && Progress.Immune.Add(id) && Sides.FirstOrDefault(s => s.Boss == id) is { } immune)
                    await MercenaryForAsync(immune, cancellationToken).ConfigureAwait(false);
            }

            bool killed = default;
            killed = await bot.Bus.InvokeAsync<bool>(new Combat.FightBoss(m => m.Id == boss.Id && Noted(m), name), cancellationToken).ConfigureAwait(false);
            // (Its fight is over too once it is nowhere in sight: the Grand Vizier of Chaos, 71 % of their life left and 63 off, was taken for dead, Diablo waited for at the
            // star 25 s among the Venom Lords, and the game left with all five seals open; run4053 02:56:09-02:57:05, 25 December 2026.)
            if (killed && boss.SuperUniqueId is { } gone && !_services.Acts.SuperUniqueKilled(gone) && !_services.ReadCorpses().Any(c => c.Id == boss.Id || c.SuperUniqueId == gone)
                && Progress.LifeLeft.TryGetValue(gone, out var atLast) && OnlyOutOfSight(atLast))
            {
                Log($"{Titled(name)} went out of sight with {atLast}% life left, and no body of theirs was seen.");
                killed = false;
            }

            if (!killed)
            {
                Log($"{Titled(name)} is not dead yet.");
                // (Not at them again alone: the mercenary dead with 72 % of the Grand Vizier's life left, the character went back to it at once, led its sixteen guards
                // about for 12 s and was out of the game at 38 % life, the boss's lost life with it; run4057 03:53:19-03:53:31, 25 December 2026.)
                if (Sides.FirstOrDefault(s => s.Boss == boss.SuperUniqueId) is { } side)
                {
                    CountAnew(side);
                    // (The dead have run out: the mercenary's again.)
                    if (_services.Acts.ByTheDead?.HasDead(bot.Player(), boss) != true)
                        Progress.HurtByTheDead.Remove(side.Boss);
                    await MercenaryForAsync(side, cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            // (Lord De Seis dead of the traps thrown ahead, and nothing in the log or the pictures told of it: run4512 11:16:25, 30 December 2026.)
            bot.Proof($"{Titled(name)} killed");
            if (boss.SuperUniqueId is { } dead)
            {
                Progress.Alive.Remove(dead);
                Progress.Dead.Add(dead);
            }

            await bot.FightNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.PickUpAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Terror's End: the five seals of the Chaos Sanctuary opened a side at a time, Lord De Seis, the Infector of Souls and
/// the Grand Vizier of Chaos killed as they come, then Diablo at the star's centre (<see cref="DiabloSealsTactic"/>).
/// </summary>
// Stage 57 of the architecture's migration: the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim onto QuestActivity, its
// seals and Diablo the DiabloSealsTactic beside it.
public sealed class TerrorsEnd : QuestActivity
{
    /// <inheritdoc/>
    public override void BeforeTown() => _seals.BeforeTown();

    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    private readonly DiabloSealsTactic _seals;

    /// <summary>The quest through <paramref name="services"/>, the seals and Diablo by <paramref name="seals"/>.</summary>
    public TerrorsEnd(QuestServices services, DiabloSealsTactic seals)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(seals);
        _seals = seals;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act4TerrorsEnd;

    /// <summary>Diablo, as the seals' tactic tells them.</summary>
    public static BossContext Diablo(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.Diablo, "Diablo", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Terror's End: to the Chaos Sanctuary.");
        await bot.TravelAsync(AreaId.ChaosSanctuary, cancellationToken).ConfigureAwait(false);
        await _seals.FightAsync(Diablo(bot.Player()), cancellationToken).ConfigureAwait(false);
        // (Not waited for the count here: from the Sanctuary the character goes to Tyrael either way, and 4 of 6 kills stood out the 3 s in vain.)
        // The quest log moves on only once Tyrael is spoken to in the Pandemonium Fortress (StrategyWiki's and almarsguides'
        // Terror's End). Run 2794: Diablo killed at 15:45:48, the log unmoved, and the character went back to hunt seals for them again.
        // (To them also when the log reads done already: their speech is what opens the red portal to Harrogath. Sereth's log
        // read done at the kill, the character went to them only for the way east, their menu offered none and no portal stood, and the character
        // went back to the Chaos Sanctuary for a Diablo who never came, twice, out of the game after 10 minutes; run3780
        // 13:25:37-13:35:33, 21 December 2026.)
        if (!IsDone(q.Context) || Services.ReadPlayer()?.Area == AreaId.ChaosSanctuary)
        {
            q.Log($"Terror's End: Diablo is dead; to Tyrael for {(IsDone(q.Context) ? "their speech and the portal east" : "the quest")}.");
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.Tyrael2, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        }

        q.Log(IsDone(q.Context) ? "Terror's End: the goal is met." : "Terror's End: the quest log has not moved on.");
    }
}
