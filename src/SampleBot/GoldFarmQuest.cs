using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;

/// <summary>
/// Gold farming: with less than 1,000 gold (carried and stashed) from level 11, or a purchase waiting for gold, the guide's
/// farming spots of her difficulty are cleared until she has the target (see the library's
/// <see cref="GoldFarmRun"/>).
/// </summary>
// Stage 52 of docs/architecture.md: moved verbatim to the library's Farming.GoldFarmRun, its statics (the request, the
// target, the farming) to the Farming.FundsRequests blackboard, which the goal runner's selector reads. This quest stays in
// QuestRunner.Quests as a forwarder until stage 69 (its place, its id and its title are the list's).
internal sealed class GoldFarmQuest : IQuest
{
    // Everything waits for gold: below 1,000 past level 10, farmed to 5,000 before anything else (quests, rewards,
    // waypoints, the Leaf staff); then played on until it falls below 10,000 again.
    // (5,000, not 50,000: the user's call; the Leaf staff costs about 1,000.)
    public const int StartBelow = 1_000, StopAt = GoldFarmOptions.DefaultStopAt, FromLevel = 11;

    /// <summary>The purchases waiting for gold, and the farming: one for the run (the statics were).</summary>
    public static FundsRequests Funds { get; } = new(StopAt, new BotLogger<FundsRequests>());

    /// <summary>
    /// Asks for gold farming until <paramref name="until"/> (at least <see cref="StopAt"/>): a purchase waiting for the
    /// gold.
    /// </summary>
    public static void Request(string why, int until = StopAt) => Funds.Request(until, why);

    /// <summary>True while gold is being farmed (until the target is reached).</summary>
    public static bool Farming => Funds.Farming;

    public QuestId Id => QuestId.Act1DenOfEvil;

    public string Title => $"Gold farming (to {Funds.Target:N0})";

    public int MinimumLevel => 1;

    // The run, made anew round the bot asking (it keeps nothing of its own).
    private static GoldFarmRun RunOf(Bot bot) =>
        new(bot, bot.Data, Funds, new GoldFarmOptions { StartBelow = StartBelow, StopAt = StopAt, FromLevel = FromLevel }, new BotLogger<GoldFarmRun>());

    private static ActivityContext Context => new(BotDiagnostics.Reporter);

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(Context, cancellationToken);
}
