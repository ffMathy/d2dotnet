using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's Act3.FightCouncil (QuestsAct3.cs) moved verbatim into CouncilTactic,
// an encounter-specific IBossTactic beside the quests that use it (Khalim's Flail, the Blackened Temple): the bot's calls
// became the ILegacyQuestSteps and ILegacyActQuests seams' (her portal OpenPortalHere), Bot.Log the quests' logger, Stuck a
// NavigationStuckException. Departure from section 3's "registers into L3's chain", and why: the quests hold it and ask it
// themselves, as Act3.FightCouncil was called; in the BossFighter's chain it would be asked by KillBoss after the walk up
// to the boss, and nothing fights the council through that walk. As an IBossTactic it holds in Travincal and fights until
// the boss the context tells is down.

/// <summary>
/// The High Council round the temple at Travincal: a town portal left standing once they are near, then the nearest
/// member still standing fought next, picking up what they drop.
/// </summary>
public sealed class CouncilTactic : IBossTacticSteps
{
    private readonly QuestServices _services;
    /// <summary>The council fought through <paramref name="services"/>.</summary>
    public CouncilTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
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
        var seen = false;
        // Not in sight and never seen, he may stand elsewhere round the temple: fought on, and not taken for killed.
        bool Down()
        {
            var there = bot.ReadMonsters().Any(context.IsBoss);
            seen |= there;
            return seen && !there;
        }

        await foreach (var mark in FightUntil(Down)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        killed.Value = Down();
    }

    // A member of the High Council: the three named ones are of the council's own classes, as their followers are
    // (monstats: councilmember1 to 3, Council Member).
    private static bool IsCouncil(Monster monster) => monster.IsEnemy && IsCouncilClass(monster.Class);

    private static bool IsCouncilClass(MonsterId kind) =>
        kind is MonsterId.CouncilMember or MonsterId.CouncilMember2 or MonsterId.CouncilMember3;

    // How far from the orb the walk first stops: the edge of the temple, where the council comes into sight.
    private const int SeenFrom = 40;

    // How far round her the council is fought.
    private const int FightReach = 40;

    /// <summary>
    /// The High Council round the temple at Travincal fought, the nearest member still standing next, picking up what
    /// they drop, until <paramref name="until"/> holds or none is in sight.
    /// </summary>
    public Task FightUntilAsync(Func<bool> until, CancellationToken cancellationToken = default) =>
        _services.Runner.RunAsync(FightUntil(until), cancellationToken: cancellationToken);

    /// <summary><see cref="FightUntilAsync"/> as a routine: the walks up to the council, the fights and the pick-ups nested.</summary>
    /// <param name="until">When it is over.</param>
    public Routine FightUntil(Func<bool> until)
    {
        ArgumentNullException.ThrowIfNull(until);
        return ct => FightUntilCore(until, ct);
    }

    private async IAsyncEnumerable<RoutineMark> FightUntilCore(Func<bool> until, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb.");
        bool CouncilNear() => bot.ReadMonsters().Any(m => IsCouncil(m) && bot.Player().Position.DistanceTo(m.Position) <= 35);
        bool CouncilInSight() => bot.ReadMonsters().Any(IsCouncil);
        // A way out first, opened before the council is met (as for Duriel): a flight is a walk into it, and the way
        // back keeps what they lost.
        // Up to them, never in among them: first to the temple's edge, where they come into sight, then closer only while none
        // is. (The walk went on to the orb in their midst, after the portal too: a teleport landed her among sixteen, 100% to
        // 61% in four seconds, and she left the game; six tries so, Travincal, Hell, 17 December 2026.)
        await foreach (var mark in bot.Walk(orb, arriveWithin: SeenFrom, until: CouncilNear, what: "the edge of the temple")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!CouncilNear())
            await foreach (var mark in bot.Walk(orb, arriveWithin: 10, until: CouncilNear, what: "the Compelling Orb")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        if (CouncilNear() && await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            QuestSteps.Log(_services.Logger, "The High Council near: a town portal left standing for the fight.");
        var pickedUp = false;
        // Six rounds in a row with no member falling end it (one wandered where she does not reach); a round in which one
        // falls does not count, so the whole council is fought in one go. (Six rounds in all ended the fight with members
        // still standing, and each try of the Blackened Temple went to Cain and back for a few more, 18 December 2026.)
        var fallen = new HashSet<UnitId>();
        int Fallen()
        {
            foreach (var m in bot.ReadMonsters())
                if (IsCouncilClass(m.Class) && !(m.GetStat(StatId.Life) > 0))
                    fallen.Add(m.Id);
            return fallen.Count;
        }

        var before = Fallen();
        // (The cap over all rounds: the whole council is nine, and a member read as fallen that was not keeps it finite.)
        for (int idle = 0, round = 0; idle < 6 && round < 30 && !until(); idle = Fallen() > before ? 0 : idle + 1, round++)
        {
            before = Fallen();
            await foreach (var mark in bot.FightNearby(FightReach)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.PickUp(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // The council members wander off the temple: the nearest one still standing next, the plain members too (the
            // quest wants every one of them dead: with only the three named ones sought, she left the rest standing and went
            // between Travincal and Cain nineteen times in one game, Hell, 18 December 2026).
            if (bot.ReadMonsters().Where(IsCouncil).MinBy(m => bot.Player().Position.DistanceTo(m.Position)) is not { } member)
            {
                // None in sight: what they dropped picked up first (the flail may be it), and when that is not the end, the
                // rest are looked for round Travincal, passing by what is not the council.
                await foreach (var mark in bot.PickUp(40)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                pickedUp = true;
                if (until())
                    break;
                await foreach (var mark in bot.Explore(() => until() || CouncilInSight())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                pickedUp = false;
                if (!CouncilInSight())
                    break;
                continue;
            }
            // (Into the fight's reach, not up to it: the fight goes the rest of the way as its tactics choose.)
            await foreach (var mark in bot.Walk(member.Position, arriveWithin: FightReach - 10, what: $"the {bot.NameOf(member.Class)}")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!pickedUp)
            await foreach (var mark in bot.PickUp(40)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
    }
}

/// <summary>
/// The Blackened Temple: the High Council at Travincal dead (most fall getting Khalim's Flail), then Cain told.
/// </summary>
public sealed class BlackenedTemple : QuestActivity
{
    private readonly CouncilTactic _council;

    /// <summary>The quest through <paramref name="services"/>, the council fought by <paramref name="council"/>.</summary>
    public BlackenedTemple(QuestServices services, CouncilTactic council)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(council);
        _council = council;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheBlackenedTemple;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain3];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("The Blackened Temple: the High Council at Travincal.");
        await foreach (var mark in bot.Travel(AreaId.Travincal)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in _council.FightUntil(() => IsDone(q.Context))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!IsDone(q.Context))
        {
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(MonsterId.DeckardCain3, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        Services.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
    }
}
