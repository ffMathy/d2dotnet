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

/// <summary>A command that leaves no item on their cursor and no panel open when it ends, however it ends.</summary>
/// <remarks>Its middleware (D2Dotnet.Automation.Items' <c>TidyMiddleware</c>) stows the cursor and closes the panels after the handler. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ILeavesTidy"/></example>
public interface ILeavesTidy;

/// <summary>A command run at the open stash: the stash is opened before it, and it is not run when the stash will not open.</summary>
/// <remarks>Its middleware (D2Dotnet.Automation.Town's <c>StashMiddleware</c>) opens it. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="INeedsStash"/></example>
public interface INeedsStash;

/// <summary>Thrown when a command is refused before it runs: the character is not where it needs them.</summary>
/// <param name="why">Why, in a player's words.</param>
public sealed class CommandRefusedException(string why) : InvalidOperationException(why);

/// <summary>A command that is a task of the panel's tree while it runs: its words, as a player says them.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.TaskTree"/>, opens the task before the handler and closes it after, however it ends. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ITellsPanel"/></example>
public interface ITellsPanel
{
    /// <summary>What the character does, in a player's words ("opening the stash").</summary>
    string Doing { get; }
}

/// <summary>A command whose time is measured: one that takes longer than its budget says so in the log, with its words.</summary>
/// <remarks>Its middleware, <see cref="CommandMiddleware.Timing"/>, measures the handler and its middleware inside. No default: a command implements it.</remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="ITimed"/></example>
public interface ITimed
{
    /// <summary>How long it may take before it is called slow.</summary>
    TimeSpan Budget { get; }
}
