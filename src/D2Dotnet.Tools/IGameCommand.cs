namespace D2Dotnet.Tools;

/// <summary>
/// A command that plays the game (stage 67 of the architecture's migration): <c>d2dotnet run ...</c> (travel, a visit, the way
/// home, the town chores, a quest, an act...) and the raw probes of <c>d2dotnet re ...</c> that send input. It runs in a
/// <see cref="GameSession"/>, inside whatever plays the game (the SampleBot, under its single-instance lock), never
/// beside a playing bot.
/// </summary>
public interface IGameCommand
{
    /// <summary>The command's words, a group and a name (<c>"run goto"</c>, <c>"re move"</c>).</summary>
    string Name { get; }

    /// <summary>What the command does, with its arguments, for the tool's help.</summary>
    string Usage { get; }

    /// <summary>
    /// Whether it runs as the bot's run (the old D2_RUN scripts: after the start's three seconds, their corpse recovered
    /// first, a stop ending it with the run's exit code 2), rather than at once, as the old probes did.
    /// </summary>
    bool IsRun { get; }

    /// <summary>Runs the command; its exit code (0 done, 1 not done or not possible now, 2 not understood).</summary>
    Task<int> RunAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken = default);
}
