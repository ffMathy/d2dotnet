using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's Act3.FightCouncil (QuestsAct3.cs) moved verbatim into CouncilTactic,
// an encounter-specific IBossTactic beside the quests that use it (Khalim's Flail, the Blackened Temple): the bot's calls
// are the ILegacyQuestSteps and ILegacyActQuests seams' (her portal OpenPortalHere), Bot.Log the quests' logger, Stuck a
// NavigationStuckException. Departure from section 3's "registers into L3's chain", and why: the quests hold it and ask it
// themselves, as Act3.FightCouncil was called; in the BossFighter's chain it would be asked by KillBoss after the walk up
// to the boss, and nothing fights the council through that walk. As an IBossTactic it holds in Travincal and fights until
// the boss the context tells is down.

/// <summary>
/// The High Council round the temple at Travincal: a town portal left standing once they are near, then the nearest
/// member still standing fought next, picking up what they drop.
/// </summary>
public sealed class CouncilTactic : IBossTactic
{
    private readonly QuestServices _services;
    private readonly ILegacyActQuests _acts;

    /// <summary>The council fought through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public CouncilTactic(QuestServices services, ILegacyActQuests acts)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        (_services, _acts) = (services, acts);
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <inheritdoc/>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area == AreaId.Travincal;
    }

    /// <summary>Fights the boss until it is dead; false when it is still alive (or never seen).</summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bot = _services.Bot;
        await FightUntilAsync(() => !bot.ReadMonsters().Any(context.IsBoss), cancellationToken).ConfigureAwait(false);
        return !bot.ReadMonsters().Any(context.IsBoss);
    }

    /// <summary>
    /// The High Council round the temple at Travincal fought, the nearest member still standing next, picking up what
    /// they drop, until <paramref name="until"/> holds or none is in sight.
    /// </summary>
    public async Task FightUntilAsync(Func<bool> until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        var bot = _services.Bot;
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb.");
        bool CouncilNear() => bot.ReadMonsters().Any(m => m.IsEnemy && m.Type is MonsterType.SuperUnique
            && bot.Player().Position.DistanceTo(m.Position) <= 35);
        // A way out first, opened before the council is met (as for Duriel): a flight is a walk into it, and the way
        // back keeps what they lost.
        await bot.WalkToAsync(orb, arriveWithin: 10, until: CouncilNear, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (CouncilNear() && await _acts.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            QuestSteps.Log(_services.Logger, "The High Council near: a town portal left standing for the fight.");
        await bot.WalkToAsync(orb, arriveWithin: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        for (var round = 0; round < 6 && !until(); round++)
        {
            await bot.FightNearbyAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            // The council members wander off the temple: the nearest one still standing next.
            if (bot.ReadMonsters().Where(m => m.IsEnemy && m.Type is MonsterType.SuperUnique or MonsterType.Unique)
                    .MinBy(m => bot.Player().Position.DistanceTo(m.Position)) is not { } member)
                break;
            await bot.WalkToAsync(member.Position, arriveWithin: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await bot.PickUpNearbyAsync(40, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Blackened Temple: the High Council at Travincal dead (most fall getting Khalim's Flail), then Cain told.
/// </summary>
public sealed class BlackenedTemple : QuestActivity
{
    private readonly ILegacyActQuests _acts;
    private readonly CouncilTactic _council;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>, the council fought by <paramref name="council"/>.</summary>
    public BlackenedTemple(QuestServices services, ILegacyActQuests acts, CouncilTactic council)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(council);
        (_acts, _council) = (acts, council);
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheBlackenedTemple;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        q.Log("The Blackened Temple: the High Council at Travincal.");
        await bot.TravelToAsync(AreaId.Travincal, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _council.FightUntilAsync(() => IsDone(q.Context), cancellationToken).ConfigureAwait(false);
        if (!IsDone(q.Context))
        {
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.DeckardCain3, speech: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        _acts.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
    }
}
