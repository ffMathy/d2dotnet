using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's RiteOfPassageQuest (QuestsAct5.cs) moved verbatim onto QuestActivity,
// its altar and the Ancients' fight the AncientsTactic beside it; IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Rite of Passage: the Altar of the Heavens on Arreat Summit touched, and the three Ancients it wakes (Talic, Madawc,
/// Korlic) fought until all are dead (<see cref="AncientsTactic"/>).
/// </summary>
public sealed class RiteOfPassage : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 3;

    /// <summary>The three Ancients: Talic, Madawc and Korlic.</summary>
    public static readonly IReadOnlyList<MonsterId> Ancients = [MonsterId.AncientBarbarian, MonsterId.AncientBarbarian2, MonsterId.AncientBarbarian3];

    private readonly AncientsTactic _ancients;

    /// <summary>The quest through <paramref name="services"/>, the altar and the Ancients by <paramref name="ancients"/>.</summary>
    public RiteOfPassage(QuestServices services, AncientsTactic ancients)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(ancients);
        _ancients = ancients;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5RiteOfPassage;

    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.ArreatSummit;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.QualKehk];

    /// <summary>The Ancients, as the altar's tactic tells them.</summary>
    public static BossContext TheAncients(MainPlayer player) =>
        new(m => Ancients.Contains(m.Class), "the Ancients", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Rite of Passage: to the Ancients on Arreat Summit.");
        await bot.TravelAsync(AreaId.ArreatSummit, cancellationToken).ConfigureAwait(false);
        await _ancients.FightAsync(TheAncients(bot.Player()), cancellationToken).ConfigureAwait(false);
        // (Until the quest log says it is done; 2 s, the fixed wait it was, caps it.)
        await Services.Clock.UntilAsync(() => IsDone(q.Context), TimeSpan.FromSeconds(2), "RiteOfPassageQuest.Run", cancellationToken).ConfigureAwait(false);
        bot.Proof(IsDone(q.Context) ? "the Ancients beaten" : "the Ancients not beaten");
        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
