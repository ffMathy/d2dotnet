using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;

/// <summary>
/// Runes from the Countess for a runeword worth having (see the library's <see cref="BossRun"/> with
/// <see cref="BossRuns.CountessForRunewordRunes"/>): three runs, a new game each; then the game goes on for 20 minutes
/// before three more.
/// </summary>
// Stage 52 of docs/architecture.md: moved verbatim to the library's Farming.BossRun; its state (the runs left, the next
// round, the target) is the BossRunState kept here, in the quest list. A forwarder until stage 69.
internal sealed class CountessRunesQuest : IQuest
{
    /// <summary>What the runs keep between them (the runs left, the next round, the target and when it was worked out).</summary>
    public BossRunState State { get; } = new();

    // (The Forgotten Tower's id: her runs are in its cellar. It is done by its own quest; this one is never "done".)
    public QuestId Id => QuestId.Act1TheForgottenTower;

    public string Title => State.Target is { } t ? $"Countess runes for {t.Plan.Runeword.Name}" : "Countess runes";

    public int MinimumLevel => 12;

    private BossRun RunOf(Bot bot) =>
        new(bot, Clock, BossRuns.CountessForRunewordRunes, State, new BossRunOptions { MinimumLevel = MinimumLevel }, new BotLogger<BossRun>());

    private static ActivityContext Context => new(BotDiagnostics.Reporter);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(Context, cancellationToken);
}
