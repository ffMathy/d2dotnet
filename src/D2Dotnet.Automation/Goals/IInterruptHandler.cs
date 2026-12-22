using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of the architecture's migration (.claude/rules/roles-and-registration.md): an interrupt that ends a try is handed to the first handler
// that claims it. Departures from the plan's shape, and why: HandleAsync takes an InterruptContext (stage 64 made it
// asynchronous, as the plan has it, with the runner); the
// handler is given the activity and the run's state beside the context (the level policy counts the activity's tries,
// the stuck handler counts the stucks in a row); a death met while a handler works (on the way out of the game, on the
// way to town) is the resolution's, so the runner brings them back as QuestRunner.Run did. Every resolution but Stop goes
// back to the selector, which picks the same activity while it is still the first not done (QuestRunner.Run's way: the
// errand's "back to the quest" is that pick).

/// <summary>What the runner does after an interrupt was handled.</summary>
public enum InterruptResolutionKind
{
    /// <summary>The same activity again (it is still the first not done).</summary>
    Resume,

    /// <summary>The selector picks again.</summary>
    Reselect,

    /// <summary>A new game was made; the selector picks again in it.</summary>
    NewGame,

    /// <summary>The run stops: the interrupt goes on to the runner's caller.</summary>
    Stop,
}

/// <summary>What the runner does after an interrupt was handled, and a death met while handling it.</summary>
/// <param name="Kind">Resume, reselect, a new game made, or stop.</param>
/// <param name="Died">A death met while the handler worked (on the way out or to town), to come back from; null for none.</param>
public sealed record InterruptResolution(InterruptResolutionKind Kind, CharacterDiedException? Died = null)
{
    /// <summary>The run stops.</summary>
    public static InterruptResolution Stop { get; } = new(InterruptResolutionKind.Stop);
}

/// <summary>What a run of the goal runner keeps between tries.</summary>
public sealed class GoalRunState
{
    /// <summary>How many tries in a row ended stuck (a try that runs through sets it to 0).</summary>
    public int StuckInRow { get; set; }
}

/// <summary>The try an interrupt ended: its activity, the run's context and the run's state.</summary>
/// <param name="Activity">The activity tried.</param>
/// <param name="Context">The run's context.</param>
/// <param name="State">What the run keeps between tries.</param>
public sealed record InterruptContext(IActivity Activity, ActivityContext Context, GoalRunState State);

/// <summary>Recovers from one kind of interrupt.</summary>
/// <remarks>
/// The <see cref="GoalRunner"/>'s defaults, in the order they are asked: <see cref="DangerInterruptHandler"/>,
/// <see cref="NeedTownInterruptHandler"/>, <see cref="DiedInterruptHandler"/>, <see cref="StuckInterruptHandler"/>
/// and <see cref="StoppedInterruptHandler"/>. The list is fixed: to add one, register a <see cref="GoalRunner"/>
/// with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IInterruptHandler"/></example>
public interface IInterruptHandler
{
    /// <summary>True when this handler is the one for <paramref name="interrupt"/>.</summary>
    bool CanHandle(AutomationInterruptedException interrupt);

    /// <summary>Recovers from <paramref name="interrupt"/>, and says what the runner does next.</summary>
    Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default);
}
