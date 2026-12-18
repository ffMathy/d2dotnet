namespace D2Dotnet.Automation.Steps.Commands;

/// <summary>A command run only in town: refused at once, with the reason, anywhere else.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.InTownOnly"/>, looks before the handler. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IInTown"/></example>
public interface IInTown;

/// <summary>A command run only out of town: refused at once, with the reason, in town.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.OutOfTownOnly"/>, looks before the handler. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IOutOfTown"/></example>
public interface IOutOfTown;

/// <summary>A command worth a picture: a key moment of the proof trail when it starts, and another when it is over.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.Proof"/>, publishes the moments. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IProven"/></example>
public interface IProven
{
    /// <summary>The moment's words, as the screenshot is named ("taking the portal home").</summary>
    string Moment { get; }
}

/// <summary>A command that leaves no item on her cursor and no panel open when it ends, however it ends.</summary>
/// <remarks>Its middleware (D2Dotnet.Automation.Items' <c>TidyMiddleware</c>) stows the cursor and closes the panels after the handler. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ILeavesTidy"/></example>
public interface ILeavesTidy;

/// <summary>A command run at the open stash: the stash is opened before it, and it is not run when the stash will not open.</summary>
/// <remarks>Its middleware (D2Dotnet.Automation.Town's <c>StashMiddleware</c>) opens it. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="INeedsStash"/></example>
public interface INeedsStash;

/// <summary>
/// A command that is broken off when its rule says so: it runs in a run of its own of the step scope, every checkpoint inside
/// asks <see cref="BreakOff"/>, and a break-off ends it with <see cref="BrokenOff"/>.
/// </summary>
/// <typeparam name="T">What the command gives.</typeparam>
/// <remarks>Run round the send by <see cref="CommandRuns"/>. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IBreakable"/></example>
public interface IBreakable<out T>
{
    /// <summary>Why it must stop now, or null to go on.</summary>
    string? BreakOff();

    /// <summary>What it gives when broken off for <paramref name="why"/>.</summary>
    /// <param name="why">The rule's reason.</param>
    T BrokenOff(string why);
}

/// <summary>A command the game may not take at once (a click refused): sent again until its result shows it was taken.</summary>
/// <typeparam name="T">What the command gives.</typeparam>
/// <remarks>Run round the send by <see cref="CommandRuns"/>. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IRetried"/></example>
public interface IRetried<in T>
{
    /// <summary>How many times it is sent at most.</summary>
    int MostAttempts { get; }

    /// <summary>Whether <paramref name="result"/> shows the game took it.</summary>
    /// <param name="result">What one send gave.</param>
    bool Taken(T result);
}

/// <summary>Thrown when a command is refused before it runs: she is not where it needs her.</summary>
/// <param name="why">Why, in a player's words.</param>
public sealed class CommandRefusedException(string why) : InvalidOperationException(why);
