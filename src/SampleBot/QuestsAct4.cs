using D2Dotnet;

/// <summary>Hell's Forge: see the library's <see cref="D2Dotnet.Automation.Quests.Act4.HellsForge"/>.</summary>
// Stage 57 of docs/architecture.md: moved verbatim to the library's Quests.Act4.HellsForge (Act3.WearInHand and
// WearOldWeapon round the strikes QuestSteps.Wield and PutBackWeapon). A forwarder until stage 69.
internal sealed class HellForgeQuest : IQuest
{
    public QuestId Id => QuestId.Act4HellForge;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act4.HellsForge(bot.QuestServices).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain4];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act4.HellsForge(bot.QuestServices).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Terror's End: see the library's <see cref="D2Dotnet.Automation.Quests.Act4.TerrorsEnd"/>.</summary>
// Stage 57 of docs/architecture.md: moved verbatim to the library's Quests.Act4.TerrorsEnd, its seals and Diablo the
// DiabloSealsTactic beside it. A forwarder until stage 69.
internal sealed class TerrorsEndQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act4.TerrorsEnd RunOf(Bot bot) =>
        new(bot.QuestServices, new D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic(bot.QuestServices, bot));

    public QuestId Id => QuestId.Act4TerrorsEnd;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}
