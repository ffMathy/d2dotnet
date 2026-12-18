using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Activities;

/// <summary>An <see cref="IActivity"/> whose run is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IActivity"/> shipped, so the routine is this interface's (every quest is one). The goal runs an activity
/// through <see cref="ActivityRuns.Of"/>, so the journeys, walks, fights and talks it nests show on the panel under it, and
/// it may be broken off cleanly at any of its marks; an activity that is not one is run as one step.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IActivitySteps"/></example>
public interface IActivitySteps : IActivity
{
    /// <summary><see cref="IActivity.RunAsync"/> as a routine.</summary>
    /// <param name="context">The run's context.</param>
    Routine Run(ActivityContext context);
}

/// <summary>Activities as routines, of any <see cref="IActivity"/>.</summary>
public static class ActivityRuns
{
    /// <summary>The run of <paramref name="activity"/>: its routine, or one step that awaits its task.</summary>
    /// <param name="activity">The activity.</param>
    /// <param name="context">The run's context.</param>
    public static Routine Of(IActivity activity, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return activity is IActivitySteps steps
            ? steps.Run(context)
            : Routines.Do("", cancellationToken => activity.RunAsync(context, cancellationToken));
    }
}
