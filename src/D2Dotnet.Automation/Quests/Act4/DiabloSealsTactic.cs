using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of docs/architecture.md: the seals and Diablo of the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim
// into DiabloSealsTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): the five seals
// opened nearest first (QuestSteps.VisitAllPresets, which stage 53 lifted from this loop: the walk within 6, the fight
// within 30, the click until no seal of its class is idle, "<seal> is open." or "did not open.", its lines named
// "Terror's End" as before), at each a second's pause and the seal's boss fought (FightSealBosses verbatim), then Diablo
// waited for at the star, the seal bosses he waits on hunted round the seals, and fought. The bot's calls are the seams'
// (Boss.Fight the FightBoss of ILegacyQuestSteps, TopUpMana ILegacyActQuests'), Bot.Log the quests' logger, Stuck a
// NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same names). Departures, and
// why: the quest holds it and asks it, as the old quest fought its own seals (the BossFighter's chain is asked by KillBoss
// after the walk to the boss, and Diablo is placed nowhere until the seals are open), as for the Act 3 tactics of stage
// 56; the Chaos Sanctuary with no seal fails with the old line, checked before the visit (VisitAllPresets would word it
// its own way). Stage 64: asynchronous (FightAsync is the old Fight, each step and wait awaited, the token passed down).

/// <summary>
/// Diablo in the Chaos Sanctuary: the five seals opened (the nearest next), the Grand Vizier of Chaos, Lord De Seis and
/// the Infector of Souls killed as they come, then Diablo, who comes only once they are dead, at the star's centre.
/// </summary>
public sealed class DiabloSealsTactic : IBossTactic
{
    /// <summary>The five seals of the Chaos Sanctuary.</summary>
    public static readonly IReadOnlyList<ObjectId> Seals =
        [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4, ObjectId.DiabloSeal5];

    // The seal bosses (superuniques.txt): the Infector of Souls, Lord De Seis and the Grand Vizier of Chaos.
    private static readonly ImmutableArray<int> SealBosses = [36, 37, 38];

    private readonly QuestServices _services;
    private readonly ILegacyActQuests _acts;

    /// <summary>The seals and Diablo through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public DiabloSealsTactic(QuestServices services, ILegacyActQuests acts)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        (_services, _acts) = (services, acts);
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
        ArgumentNullException.ThrowIfNull(context);
        var bot = _services.Bot;
        var clock = _services.Clock;
        if (!Seals.Any(s => bot.PresetPosition(s) is not null))
            throw new NavigationStuckException("The Chaos Sanctuary places no seals.");
        var star = bot.PresetPosition(ObjectId.DiabloStartPoint) ?? Seals.Select(s => bot.PresetPosition(s)).OfType<Point>().First();
        await new QuestSteps(_services, "Terror's End")
            .VisitAllPresets(Seals, async (_, ct) =>
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(1000), "TerrorsEndQuest.Run", ct).ConfigureAwait(false);
                await FightSealBossesAsync(ct).ConfigureAwait(false);
            })
            .RunAsync(cancellationToken).ConfigureAwait(false);

        bot.Proof("the seals open");
        bool DiabloNear() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m));
        async Task<bool> WaitForDiabloAsync()
        {
            // Mana up before he comes (she met him at 2%, after the teleports round the seals: one cast, then running).
            await _acts.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.WalkToAsync(star, arriveWithin: 10, until: DiabloNear, cancellationToken: cancellationToken).ConfigureAwait(false);
            var waitUntil = clock.Time.GetUtcNow().AddSeconds(20);
            while (!DiabloNear() && clock.Time.GetUtcNow() < waitUntil)
            {
                await bot.FightNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
                await clock.DelayAsync(TimeSpan.FromMilliseconds(500), "TerrorsEndQuest.WaitForDiablo", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            return DiabloNear();
        }

        // Diablo comes only once the three seal bosses are dead. One not met at its seal (Lord De Seis comes out
        // later and further off than the others: three tries in a row waited for Diablo in vain, De Seis alive) is
        // hunted round the seals, and Diablo waited for again.
        for (var hunt = 0; !await WaitForDiabloAsync().ConfigureAwait(false); hunt++)
        {
            if (hunt >= 2)
                throw new NavigationStuckException("Diablo did not come (a seal boss still alive?).");
            Log("Diablo did not come: hunting the seal bosses still alive round the seals.");
            var spots = Seals.Select(s => bot.PresetPosition(s)).OfType<Point>().ToList();
            while (spots.Count > 0)
            {
                var here = bot.Player().Position;
                var spot = spots.MinBy(p => here.DistanceTo(p));
                spots.Remove(spot);
                await bot.WalkToAsync(spot, arriveWithin: 8, until: () => SealBossInSight() is not null, cancellationToken: cancellationToken).ConfigureAwait(false);
                await FightSealBossesAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        if (!await bot.FightBossAsync(m => m.IsEnemy && context.IsBoss(m), context.Name, cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        Log($"{context.Name} killed.");
        bot.Proof($"{context.Name} killed");
        return true;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // The nearest seal boss alive within 60.
    private Monster? SealBossInSight()
    {
        var bot = _services.Bot;
        var here = bot.Player().Position;
        return bot.ReadMonsters().Where(m => m.IsEnemy && m.LifePercent > 0 && here.DistanceTo(m.Position) <= 60
                                             && (m.SuperUniqueId is { } id ? SealBosses.Contains(id) : m.Type == MonsterType.SuperUnique))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    // The boss a seal calls (with its minions) fought until none is in sight. It comes a moment after the seal opens,
    // sometimes well off it: watched for up to 5 s, within 60 (one second within 45 missed Lord De Seis).
    private async Task FightSealBossesAsync(CancellationToken cancellationToken)
    {
        var bot = _services.Bot;
        var clock = _services.Clock;
        var watchUntil = clock.Time.GetUtcNow().AddSeconds(5);
        for (var round = 0; round < 6; round++)
        {
            Monster? boss;
            while ((boss = SealBossInSight()) is null && round == 0 && clock.Time.GetUtcNow() < watchUntil)
            {
                await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
                await clock.DelayAsync(TimeSpan.FromMilliseconds(250), "TerrorsEndQuest.FightSealBosses", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            if (boss is null)
                return;
            Log($"Seal boss {boss.Class} (superunique {boss.SuperUniqueId}) {bot.Player().Position.DistanceTo(boss.Position):F0} away: fighting it.");
            await bot.FightBossAsync(m => m.Id == boss.Id, boss.Class.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Terror's End: the five seals of the Chaos Sanctuary opened (the nearest next), the Grand Vizier of Chaos, Lord De
/// Seis and the Infector of Souls killed as they come, then Diablo at the star's centre (<see cref="DiabloSealsTactic"/>).
/// </summary>
// Stage 57 of docs/architecture.md: the SampleBot's TerrorsEndQuest (QuestsAct4.cs) moved verbatim onto QuestActivity, its
// seals and Diablo the DiabloSealsTactic beside it.
public sealed class TerrorsEnd : QuestActivity
{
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
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        q.Log("Terror's End: to the Chaos Sanctuary.");
        await bot.TravelToAsync(AreaId.ChaosSanctuary, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _seals.FightAsync(Diablo(bot.Player()), cancellationToken).ConfigureAwait(false);
        await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(3000), "TerrorsEndQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        q.Log(IsDone(q.Context) ? "Terror's End: the goal is met." : "Terror's End: the quest log has not moved on.");
    }
}
