using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's EveOfDestructionQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity, its waves and Baal the BaalWavesTactic beside it; IsDone (Act3.GoalMet) QuestActivity's default.

/// <summary>
/// Eve of Destruction: the Throne of Destruction cleared of Baal's five waves of minions, then Baal followed through theirs
/// portal into the Worldstone Chamber and killed (<see cref="BaalWavesTactic"/>).
/// </summary>
public sealed class EveOfDestruction : QuestActivity
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;

    private readonly BaalWavesTactic _waves;

    /// <inheritdoc/>
    // (The guides level on Baal's waves: maxroll's "Nightmare Baal runs 41-60, Hell Chaos and Baal runs 60+", DiabloBytes'
    // "Baal 58-70". 15 December 2026: driven out six times, the character was sent to level in the Worldstone Keep's second level
    // instead, for less experience than the waves give.)
    public override bool TriesLevelCharacter => true;

    /// <summary>The quest through <paramref name="services"/>, the waves and Baal by <paramref name="waves"/>.</summary>
    public EveOfDestruction(QuestServices services, BaalWavesTactic waves)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(waves);
        _waves = waves;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5EveOfDestruction;

    /// <summary>Baal, as the waves' tactic tells them.</summary>
    public static BossContext Baal(MainPlayer player) =>
        new(m => m.IsEnemy && m.Class == MonsterId.BaalCrab, "Baal", player);

    // How long the worldstone's breaking may take after Baal's death before the character gives up waiting in the chamber.
    private static readonly TimeSpan WorldstoneBreaks = TimeSpan.FromSeconds(40);

    // A cap on the wait for the quest log in town, which ends as the quest shows there: up to seven seconds after the character was home
    // (home at 00:28:50, "None" still at 00:28:53, "RewardGranted" by 00:29:00, and a fourth try begun meanwhile, run3885, 23 December 2026).
    private static readonly TimeSpan CountedInTown = TimeSpan.FromSeconds(20);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        // Back from town after a flight: through their portal, Baal as hurt as the character left them. (Asked for the throne only, the way
        // refused the portal that stood in the chamber, no level leading there from the map's: through the Worldstone Keep again, run3885
        // 00:22:51, 23 December 2026.)
        if (bot.Player().Area != AreaId.WorldstoneChamber)
            await bot.ReturnThroughPortalAsync(AreaId.WorldstoneChamber, cancellationToken).ConfigureAwait(false);
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            q.Log("Eve of Destruction: to Baal's throne.");
            await bot.TravelAsync(AreaId.ThroneOfDestruction, cancellationToken).ConfigureAwait(false);
        }

        await _waves.FightAsync(Baal(bot.Player()), cancellationToken).ConfigureAwait(false);
        await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        // The worldstone breaks after Baal's death (its shake, Tyrael's debris, Baal's head), and the game counts the quest
        // at its end, with them still in the chamber: the character went home by portal in the middle of it and the log stayed at
        // "QuestInitiated" (run3790, 15:43:37, 21 December 2026); the Barbarian's, who stayed, was counted there (run3714,
        // 19:07:30, 20 December 2026). So the character waits in the chamber for the count or for Tyrael, who comes at its end. (The
        // cap: the sequence's length, which the game does not tell.)
        if (!IsDone(q.Context) && bot.Player().Area == AreaId.WorldstoneChamber
            && !bot.ReadMonsters().Any(m => m.Class == MonsterId.BaalCrab && m.LifePercent > 0))
        {
            q.Log("Eve of Destruction: Baal is dead; waiting in the chamber while the worldstone breaks, for the quest to be counted.");
            await bot.Clock.UntilAsync(() => IsDone(q.Context) || bot.ReadMonsters().Any(m => m.Class == MonsterId.Tyrael3), WorldstoneBreaks,
                "Eve.WorldstoneBreaks", cancellationToken).ConfigureAwait(false);
            await WaitUntilCountedAsync(q.Context, cancellationToken).ConfigureAwait(false);
        }

        // Baal dead and the log still blank: the game writes this quest into their log only once the character has left the Worldstone
        // Chamber (Baal killed at 18:54:44, run3713, 20 December 2026: the quest stayed "None" while the character looked for them there
        // eight times more, "Baal was not seen"; the Warlock's, 19 December, was counted on their way home after it). Home,
        // and read again.
        if (!IsDone(q.Context) && bot.Player().Area == AreaId.WorldstoneChamber
            && !bot.ReadMonsters().Any(m => m.Class == MonsterId.BaalCrab && m.LifePercent > 0))
        {
            q.Log("Eve of Destruction: Baal is dead and the quest log has not moved on: home, where the game counts it.");
            if (await bot.Bus.InvokeAsync<bool>(new Town.TakePortalHome("home after Baal, for the quest to be counted"), cancellationToken).ConfigureAwait(false))
                await bot.Clock.UntilAsync(() => IsDone(q.Context), CountedInTown, "Quest.Counted", cancellationToken).ConfigureAwait(false);
        }

        q.Log(IsDone(q.Context) ? $"{Quest}: the goal is met." : $"{Quest}: the quest log has not moved on.");
    }
}
