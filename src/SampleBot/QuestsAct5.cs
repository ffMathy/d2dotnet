using D2Dotnet;
using Act5 = D2Dotnet.Automation.Quests.Act5;

/// <summary>Prison of Ice: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.PrisonOfIce"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.PrisonOfIce. A forwarder until stage 69.
internal sealed class PrisonOfIceQuest : IQuest
{
    public QuestId Id => QuestId.Act5PrisonOfIce;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new Act5.PrisonOfIce(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.Malah];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new Act5.PrisonOfIce(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Betrayal of Harrogath: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.BetrayalOfHarrogath"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.BetrayalOfHarrogath. A forwarder until
// stage 69.
internal sealed class BetrayalOfHarrogathQuest : IQuest
{
    public QuestId Id => QuestId.Act5BetrayalOfHarrogath;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new Act5.BetrayalOfHarrogath(bot.QuestServices).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.Drehya];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new Act5.BetrayalOfHarrogath(bot.QuestServices).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Rite of Passage: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.RiteOfPassage"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.RiteOfPassage, its altar and the Ancients
// the AncientsTactic beside it. A forwarder until stage 69.
internal sealed class RiteOfPassageQuest : IQuest
{
    private static Act5.RiteOfPassage RunOf(Bot bot) => new(bot.QuestServices, new Act5.AncientsTactic(bot.QuestServices, bot));

    public QuestId Id => QuestId.Act5RiteOfPassage;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.QualKehk];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Eve of Destruction: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.EveOfDestruction"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.EveOfDestruction, its waves and Baal the
// BaalWavesTactic beside it. The quest's static _wavesBegunAt is the tactic's state: this forwarder (one, in the static
// QuestRunner.Quests) keeps the tactic of its bot, so the waves stay begun over a trip to town and back, as before. A
// forwarder until stage 69.
internal sealed class EveOfDestructionQuest : IQuest
{
    private (Bot Bot, Act5.BaalWavesTactic Waves)? _waves;

    private Act5.EveOfDestruction RunOf(Bot bot)
    {
        if (_waves is not { } kept || !ReferenceEquals(kept.Bot, bot))
            _waves = (bot, new Act5.BaalWavesTactic(bot.QuestServices, bot));
        return new(bot.QuestServices, _waves.Value.Waves);
    }

    public QuestId Id => QuestId.Act5EveOfDestruction;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Rescue on Mount Arreat: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.RescueOnMountArreat"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.RescueOnMountArreat. A forwarder until
// stage 69.
internal sealed class RescueOnMountArreatQuest : IQuest
{
    public QuestId Id => QuestId.Act5RescueOnMountArreat;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new Act5.RescueOnMountArreat(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.QualKehk];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new Act5.RescueOnMountArreat(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The end of a difficulty: see the library's <see cref="D2Dotnet.Automation.Quests.Act5.TheEnd"/>.</summary>
// Stage 58 of docs/architecture.md: moved verbatim to the library's Quests.Act5.TheEnd (QuestRunner.Run reaches it through
// Quests.Act5.NextDifficulty). A forwarder until stage 69.
internal static class TheEnd
{
    /// <summary>True when the red portal took her out of the game to the character selection.</summary>
    public static Task<bool> EnterAsync(Bot bot, CancellationToken cancellationToken = default) => new Act5.TheEnd(bot.QuestServices, bot).EnterAsync(cancellationToken);
}
