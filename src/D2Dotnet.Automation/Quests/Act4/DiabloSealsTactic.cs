using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of docs/architecture.md: the seals and Diablo of the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim
// into DiabloSealsTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): the five seals
// opened nearest first (QuestSteps.VisitAllPresets, which stage 53 lifted from this loop: the walk within 6, the fight
// within 30, the click until no seal of its class is idle, "<seal> is open." or "did not open.", its lines named
// "Terror's End" as before), at each a second's pause and the seal's boss fought (FightSealBosses verbatim), then Diablo
// waited for at the star, the seal bosses he waits on hunted round the seals, and fought. The bot's calls became the seams'
// (Boss.Fight the FightBoss of ILegacyQuestSteps, TopUpMana ILegacyActQuests'), Bot.Log the quests' logger, Stuck a
// NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same names). Departures, and
// why: the quest holds it and asks it, as the old quest fought its own seals (the BossFighter's chain is asked by KillBoss
// after the walk to the boss, and Diablo is placed nowhere until the seals are open), as for the Act 3 tactics of stage
// 56; the Chaos Sanctuary with no seal fails with the old line, checked before the visit (VisitAllPresets would word it
// its own way). Stage 64: asynchronous (FightAsync is the old Fight, each step and wait awaited, the token passed down).

// (2026-12-14, runs 2653 to 2665: the seals nearest first took her by teleport through the middle, 32 to 47 monsters in
// sight at once, and a seal boss on top of them: driven out or dead within a minute at each. Now a portal at the entrance,
// the way to each side fought clear as a level is for its monsters (FieldMode.Clearing: what is in reach before the next
// hop, half the mana kept), one side at a time, and what is done kept for the way back from town.)

/// <summary>
/// Diablo in the Chaos Sanctuary: a town portal at the entrance, the way fought clear, and the seals a side at a time:
/// Lord De Seis's, the Infector of Souls's, then the Grand Vizier of Chaos's, each side's boss killed before the next;
/// then Diablo, who comes only once they are dead, at the star's centre.
/// </summary>
public sealed class DiabloSealsTactic : IBossTacticSteps
{
    /// <summary>The five seals of the Chaos Sanctuary.</summary>
    public static readonly IReadOnlyList<ObjectId> Seals =
        [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4, ObjectId.DiabloSeal5];

    private sealed record Side(int Boss, string Name, ImmutableArray<ObjectId> Seals)
    {
        /// <summary>Where the boss comes out, by the layout of its seal's preset; null: at the seal.</summary>
        public Lair? Lair { get; init; }
    }

    // Where a seal boss comes out when it is not at its seal: the Sanctuary's seal rooms come in two layouts, told by the
    // seal's preset lying on the line Mark (its x or y); in the first he comes at First, else at Second. Lord De Seis comes
    // out well off his seal: kolbot's Diablo.js (getLayout(394, 7773); 7771,5196 or 7798,5186), and d2bs's other
    // Sanctuary scripts have the same. Five tries in the logs watched 5 s within 60 of his seal and never met him.
    private sealed record Lair(int Mark, Point First, Point Second)
    {
        public Point Of(Point seal) => seal.X == Mark || seal.Y == Mark ? First : Second;
    }

    // The seal bosses (superuniques.txt's rows) with their seals (objects.txt's 392 to 396), in the order they are taken:
    // one seal calls Lord De Seis, two the Infector of Souls (the log's: DiabloSeal1 opened, the Infector came) and two the
    // Grand Vizier of Chaos, who is immune to fire from Nightmare on and is taken with all else dead.
    private static readonly ImmutableArray<Side> Sides =
    [
        new(37, "Lord De Seis", [ObjectId.DiabloSeal3]) { Lair = new Lair(7773, new Point(7771, 5196), new Point(7798, 5186)) },
        new(36, "the Infector of Souls", [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2]),
        new(38, "the Grand Vizier of Chaos", [ObjectId.DiabloSeal4, ObjectId.DiabloSeal5]),
    ];

    // Back to town for her mercenary twice a game at most: a third time he is not to be had (no gold).
    private const int MostMercenaryTrips = 2;

    // Below this life no seal that calls a boss is opened: to town to be healed first, so many times a game at most. (At 40%
    // with no healing potion left she opened the Infector of Souls's and was dead five seconds after, 2026-12-14, 14:08:56.)
    private const int LifeForASeal = 70, MostHealingTrips = 6;

    private readonly QuestServices _services;

    private ChaosSanctuaryProgress Progress => _services.Acts.Sanctuary;

    /// <summary>The seals and Diablo through <paramref name="services"/>.</summary>
    public DiabloSealsTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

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
    /// for and fought; true when he was killed.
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
        var clock = _services.Clock;
        if (!Seals.Any(s => bot.PresetPosition(s) is not null))
            throw new NavigationStuckException("The Chaos Sanctuary places no seals.");
        var star = bot.PresetPosition(ObjectId.DiabloStartPoint) ?? Seals.Select(s => bot.PresetPosition(s)).OfType<Point>().First();
        yield return new RoutineMark("a town portal at the Chaos Sanctuary's entrance");
        await bot.OpenPortalHereAsync(cancellationToken).ConfigureAwait(false);
        var field = bot.Acts.Field;
        if (field is not null)
            // (Nothing but the seals' three is needed there: Nightmare's Doom Knights are immune to fire, the Venom Lords and
            // Storm Casters resist three quarters of it, and stopping for them is what drove her out.)
            field.Clearing = field.Passing = true;
        try
        {
            // (The seals' sides as a routine: the walks to them and their fights shown under the boss's task.)
            await foreach (var mark in ((Routine)TakeSides)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        finally
        {
            if (field is not null)
                field.Clearing = field.Passing = false;
        }

        bot.Proof("the seals open");
        bool DiabloNear() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m));
        async IAsyncEnumerable<RoutineMark> WaitForDiablo([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // Mana up before he comes (she met him at 2%, after the teleports round the seals: one cast, then running).
            yield return new RoutineMark("waiting for Diablo at the star");
            await _services.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            await foreach (var mark in bot.Walk(star, arriveWithin: 10, until: DiabloNear, what: "the pentagram")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            var waitUntil = clock.Time.GetUtcNow().AddSeconds(20);
            while (!DiabloNear() && clock.Time.GetUtcNow() < waitUntil)
            {
                await foreach (var mark in bot.FightNearby(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                // (Half a second between fights, ended the moment he is near: before, the half second ran out first.)
                await clock.UntilAsync(DiabloNear, TimeSpan.FromMilliseconds(500), "TerrorsEndQuest.WaitForDiablo", cancellationToken).ConfigureAwait(false);
            }
        }

        // Diablo comes only once the three seal bosses are dead. One not met at its seal (Lord De Seis comes out
        // later and further off than the others: three tries in a row waited for Diablo in vain, De Seis alive) is
        // hunted round the seals, and Diablo waited for again.
        for (var hunt = 0; ; hunt++)
        {
            await foreach (var mark in WaitForDiablo(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (DiabloNear())
                break;
            if (hunt >= 2)
                throw new NavigationStuckException("Diablo did not come (a seal boss still alive?).");
            Log("Diablo did not come: hunting the seal bosses still alive round the seals.");
            // (Those not seen dead; all of them when every one is thought to be.)
            var missing = Sides.Where(s => !Progress.Dead.Contains(s.Boss)).SelectMany(s => s.Seals).ToList();
            Progress.Dead.Clear();
            var seals = missing.Count > 0 ? missing : [.. Seals];
            var spots = seals.Select(s => bot.PresetPosition(s)).OfType<Point>().ToList();
            await foreach (var mark in Hunt(spots)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        await foreach (var mark in bot.KillBoss(m => m.IsEnemy && context.IsBoss(m), context.Name, killed)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // The three sides one after the other, then back to each boss a fight ended with alive, twice at most.
    private async IAsyncEnumerable<RoutineMark> TakeSides([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        foreach (var side in Sides)
        {
            var shut = side.Seals.Where(s => !Progress.Open.Contains(s) && bot.PresetPosition(s) is not null).ToList();
            if (shut.Count == 0)
            {
                // (Opened before a trip to town, and its boss not met: he waits there.)
                if (!Progress.Dead.Contains(side.Boss) && !Progress.Alive.Contains(side.Boss))
                {
                    yield return new RoutineMark($"hunting {side.Name} by his seals");
                    await foreach (var mark in Hunt(SpotsOf(side))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }

                continue;
            }

            yield return new RoutineMark($"getting ready for {side.Name}");
            await ReadyForAsync(side, cancellationToken).ConfigureAwait(false);
            await foreach (var mark in (new QuestSteps(bot, "Terror's End")
                .VisitAllPresets(shut, async (seal, ct) =>
                {
                    Progress.Open.Add(seal);
                    await FightSealBossesAsync(ct).ConfigureAwait(false);
                    // (Not met at his seal: where he comes out.)
                    if (side.Lair is { } lair && !Progress.Dead.Contains(side.Boss) && !Progress.Alive.Contains(side.Boss)
                        && bot.PresetPosition(seal) is { } at)
                    {
                        Log($"{Titled(side.Name)} did not come to his seal: to where he comes out.");
                        await HuntAsync([lair.Of(at)], ct).ConfigureAwait(false);
                    }

                    if (!Progress.Dead.Contains(side.Boss) && shut.Any(s => !Progress.Open.Contains(s)))
                        HealedFor(side);
                }, new VisitOptions { CallsABossAt = at => side.Lair is { } lair ? [lair.Of(at)] : [] })
                .Run())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        for (var hunt = 0; Sides.FirstOrDefault(s => Progress.Alive.Contains(s.Boss)) is { } alive; hunt++)
        {
            if (hunt >= 2)
                throw new NavigationStuckException($"{Titled(alive.Name)} is still alive: Diablo does not come while he is.");
            Log($"{Titled(alive.Name)} is still alive: back to him before Diablo.");
            yield return new RoutineMark($"back to {alive.Name} before Diablo");
            await ReadyForAsync(alive, cancellationToken).ConfigureAwait(false);
            await foreach (var mark in Hunt(SpotsOf(alive))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    // Where a side's boss is looked for: its seals, and where he comes out.
    private List<Point> SpotsOf(Side side) =>
    [
        .. side.Seals.Select(s => _services.PresetPosition(s)).OfType<Point>(),
        .. side.Lair is { } lair ? side.Seals.Select(s => _services.PresetPosition(s)).OfType<Point>().Select(lair.Of) : [],
    ];

    private static string Titled(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    // Before a side: her mana up, and her mercenary alive when only he can hurt its boss.
    private async Task ReadyForAsync(Side side, CancellationToken cancellationToken)
    {
        var bot = _services;
        HealedFor(side);
        await bot.TopUpManaAsync(70, cancellationToken).ConfigureAwait(false);
        if (!bot.Profile.Immunity.Mercenary || !ImmuneToHer(side.Boss))
            return;
        bool Beside() => bot.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0);
        // (He comes after her a moment later than her hop.)
        if (Beside() || await bot.Clock.UntilAsync(Beside, TimeSpan.FromSeconds(3), "TerrorsEndQuest.ForHim", cancellationToken).ConfigureAwait(false))
            return;
        if (Progress.MercenaryTrips >= MostMercenaryTrips)
        {
            Log($"Only a mercenary can hurt {side.Name}, and she has none: on without him.");
            return;
        }

        Progress.MercenaryTrips++;
        throw new NeedTownException($"Only her mercenary can hurt {side.Name}, and he is not with her: to town for him.");
    }

    // Hurt, she is healed in town before the seal that calls him; the portal at the entrance stands for it.
    private void HealedFor(Side side)
    {
        if (_services.Player().LifePercent is not (< LifeForASeal and var life) || Progress.HealingTrips >= MostHealingTrips)
            return;
        Progress.HealingTrips++;
        throw new NeedTownException($"{life}% life, too little for {side.Name}: healed in town before his seal is opened.");
    }

    /// <summary>A seal boss none of her attacks hurt and immune to lightning as well is not fought.</summary>
    internal static bool NotToFight(bool immuneToHer, int lightningResisted) => immuneToHer && lightningResisted >= 100;

    // Whether none of her attacks hurts the super unique of this row, by the game's tables (he is not there yet).
    private bool ImmuneToHer(int boss)
    {
        var data = _services.Data;
        return data.SuperUniques.Find(boss) is { } unique && data.Monsters.FirstOrDefault(m => m.Code == unique.MonsterCode) is { } kind
            && _services.Acts.Monsters.IsImmune(_services.Player(), new Monster
            {
                Class = kind.Id,
                Type = MonsterType.SuperUnique,
                SuperUniqueId = boss,
                Mods = [.. new[] { unique.Mods.First, unique.Mods.Second, unique.Mods.Third }.Where(m => m != 0)],
            });
    }

    // Round the spots, the nearest next, for the seal bosses about them.
    private Task HuntAsync(List<Point> spots, CancellationToken cancellationToken) =>
        _services.Runner.RunAsync(Hunt(spots), cancellationToken: cancellationToken);

    private Routine Hunt(List<Point> spots) => ct => HuntCore(spots, ct);

    private async IAsyncEnumerable<RoutineMark> HuntCore(List<Point> spots, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        while (spots.Count > 0)
        {
            var here = bot.Player().Position;
            var spot = spots.MinBy(p => here.DistanceTo(p));
            spots.Remove(spot);
            await foreach (var mark in bot.Walk(spot, arriveWithin: 8, until: () => SealBossInSight() is not null, what: "a seal")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // A seal here still shut (one never clicked holds its boss back, and Diablo with him): opened now.
            if (bot.ReadObjects().FirstOrDefault(o => Seals.Contains(o.Class) && o.Mode == 0 && o.Position.DistanceTo(spot) <= 10) is { } shut)
            {
                Log($"{shut.Class} is still shut: opening it.");
                await foreach (var mark in bot.UseObject(shut.Class, new StrongBox<bool>(), until: () => !bot.ReadObjects().Any(o => o.Class == shut.Class && o.Mode == 0))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            await foreach (var mark in FightSealBosses()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    // The nearest seal boss alive within 60.
    private Monster? SealBossInSight()
    {
        var bot = _services;
        var here = bot.Player().Position;
        return bot.ReadMonsters().Where(m => m.IsEnemy && m.LifePercent > 0 && here.DistanceTo(m.Position) <= 60
                                             && (m.SuperUniqueId is { } id ? Sides.Any(s => s.Boss == id) : m.Type == MonsterType.SuperUnique))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    // A seal boss alive anywhere the game holds units for her, however far.
    private Monster? SealBossLoaded()
    {
        var here = _services.Player().Position;
        return _services.ReadMonsters().Where(m => m.IsEnemy && m.LifePercent > 0 && m.SuperUniqueId is { } id && Sides.Any(s => s.Boss == id))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    // The boss a seal calls (with its minions) fought until none is in sight. It comes a moment after the seal opens,
    // sometimes well off it: watched for up to 5 s, within 60 (one second within 45 missed Lord De Seis).
    private Task FightSealBossesAsync(CancellationToken cancellationToken) =>
        _services.Runner.RunAsync(FightSealBosses(), cancellationToken: cancellationToken);

    private Routine FightSealBosses() => ct => FightSealBossesCore(ct);

    private async IAsyncEnumerable<RoutineMark> FightSealBossesCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        var started = clock.Time.GetUtcNow();
        var watchUntil = started.AddSeconds(5);
        for (var round = 0; round < 6; round++)
        {
            Monster? boss;
            while ((boss = SealBossInSight()) is null && round == 0 && clock.Time.GetUtcNow() < watchUntil)
            {
                // A seal boss the game has already put down anywhere in the rooms it holds: to him at once, the watch over. Where
                // and when he came is logged, for the spots he comes out at by the game's own placing (kolbot's fixed points
                // missed Lord De Seis five times, and the watch at his seal cost 5 to 7 s).
                if (SealBossLoaded() is { } far)
                {
                    var here = bot.Player().Position;
                    Log($"{Titled(Sides.FirstOrDefault(s => s.Boss == far.SuperUniqueId)?.Name ?? far.Class.ToString())} came out at {far.Position.X},{far.Position.Y}, "
                        + $"{here.DistanceTo(far.Position):F0} from her, {(clock.Time.GetUtcNow() - started).TotalMilliseconds:F0} ms after the watch began: to him.");
                    await foreach (var mark in bot.Walk(far.Position, arriveWithin: 30, until: () => SealBossInSight() is not null, what: Sides.FirstOrDefault(s => s.Boss == far.SuperUniqueId)?.Name ?? bot.NameOf(far.Class))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    watchUntil = clock.Time.GetUtcNow().AddSeconds(2);
                    continue;
                }

                await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                // (A look between fights, ended the moment a seal boss is loaded.)
                await clock.UntilAsync(() => SealBossLoaded() is not null, TimeSpan.FromMilliseconds(100), "TerrorsEndQuest.FightSealBosses", cancellationToken).ConfigureAwait(false);
            }

            if (boss is null)
                yield break;
            var name = Sides.FirstOrDefault(s => s.Boss == boss.SuperUniqueId)?.Name ?? boss.Class.ToString();
            // (One none of her attacks hurts and immune to lightning too, which Static Field could take down to its floor
            // only: not fought, a new game gives him other modifiers. The coordinator's condition for the try of 15 December 2026.)
            var monsters = _services.Acts.Monsters;
            if (monsters.IsImmune(bot.Player(), boss) && NotToFight(true, monsters.Resistance(bot.Player(), boss, StatId.LightningResist)))
                throw new TooDangerousException($"{Titled(name)} is immune to all she casts, lightning too: a new game for other modifiers.");
            Log($"{Titled(name)} is {bot.Player().Position.DistanceTo(boss.Position):F0} away: fighting him.");
            // (Still alive when a fight of him ends otherwise, a trip to town among it: kept so until he is seen dead.)
            if (boss.SuperUniqueId is { } id)
                Progress.Alive.Add(id);
            var killed = new StrongBox<bool>();
            await foreach (var mark in BossFights.Of(bot.Bosses, m => m.Id == boss.Id, name, killed)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!killed.Value)
            {
                Log($"{Titled(name)} is not dead yet.");
                yield break;
            }

            if (boss.SuperUniqueId is { } dead)
            {
                Progress.Alive.Remove(dead);
                Progress.Dead.Add(dead);
            }

            await foreach (var mark in bot.FightNearby(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.PickUp(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }
}

/// <summary>
/// Terror's End: the five seals of the Chaos Sanctuary opened a side at a time, Lord De Seis, the Infector of Souls and
/// the Grand Vizier of Chaos killed as they come, then Diablo at the star's centre (<see cref="DiabloSealsTactic"/>).
/// </summary>
// Stage 57 of docs/architecture.md: the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim onto QuestActivity, its
// seals and Diablo the DiabloSealsTactic beside it.
public sealed class TerrorsEnd : QuestActivity
{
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

    /// <summary>Diablo, as the seals' tactic tells him.</summary>
    public static BossContext Diablo(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.Diablo, "Diablo", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Terror's End: to the Chaos Sanctuary.");
        await foreach (var mark in bot.Travel(AreaId.ChaosSanctuary)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in BossTactics.Fight(_seals, Diablo(bot.Player()), new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        // The quest log moves on only once Tyrael is spoken to in the Pandemonium Fortress (StrategyWiki's and almarsguides'
        // Terror's End). Run 2794: Diablo killed at 15:45:48, the log unmoved, and she went back to hunt seals for him again.
        if (!IsDone(q.Context))
        {
            q.Log("Terror's End: Diablo is dead; to Tyrael for the quest.");
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(MonsterId.Tyrael2, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        }

        q.Log(IsDone(q.Context) ? "Terror's End: the goal is met." : "Terror's End: the quest log has not moved on.");
    }
}
