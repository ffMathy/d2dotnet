using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's EveOfDestructionQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity, its waves and Baal the BaalWavesTactic beside it; IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Eve of Destruction: the Throne of Destruction cleared of Baal's five waves of minions, then Baal followed through his
/// portal into the Worldstone Chamber and killed (<see cref="BaalWavesTactic"/>).
/// </summary>
public sealed class EveOfDestruction : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    private readonly BaalWavesTactic _waves;

    /// <inheritdoc/>
    // (The guides level on Baal's waves: maxroll's "Nightmare Baal runs 41-60, Hell Chaos and Baal runs 60+", DiabloBytes'
    // "Baal 58-70". 15 December 2026: driven out six times, she was sent to level in the Worldstone Keep's second level
    // instead, for less experience than the waves give.)
    public override bool TriesLevelHer => true;

    /// <summary>The quest through <paramref name="services"/>, the waves and Baal by <paramref name="waves"/>.</summary>
    public EveOfDestruction(QuestServices services, BaalWavesTactic waves)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(waves);
        _waves = waves;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5EveOfDestruction;

    /// <summary>Baal, as the waves' tactic tells him.</summary>
    public static BossContext Baal(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.BaalCrab, "Baal", player);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            q.Log("Eve of Destruction: to Baal's throne.");
            await foreach (var mark in bot.Travel(AreaId.ThroneOfDestruction)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        await _waves.FightAsync(Baal(bot.Player()), cancellationToken).ConfigureAwait(false);
        await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
