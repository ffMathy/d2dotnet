namespace D2Dotnet.Automation.Goals;

// (2026-12-16: the character left the game for their life, while the potions drunk before it had brought it back up already.)
/// <summary>Leaving the game for their life, called off when their life came back before the menu's Save and Exit.</summary>
/// <remarks>
/// The default is <see cref="ActivityPreparation"/>, through the session's <see cref="Session.GameSessionManager.ExitForLifeAsync"/>:
/// with the game's menu open the single-player game stands still, and their life is looked at once more. The danger handlers
/// ask it for a <see cref="World.LowLifeException"/>; any other exit is <see cref="IActivityPreparation.ExitAndRetryAsync"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="ILifeExit"/></example>
public interface ILifeExit
{
    /// <summary>Out of the game for their life, and a new game; false when it was called off and the character plays on.</summary>
    /// <param name="reason">Why, in a player's words, for the log.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> ExitForLifeAsync(string reason, CancellationToken cancellationToken = default);
}

/// <summary>The one way out of the game for a danger: for their life through <see cref="ILifeExit"/>, any other through <see cref="IActivityPreparation.ExitAndRetryAsync"/>.</summary>
public static class DangerExits
{
    /// <summary>Out of the game for <paramref name="danger"/>; false when the leaving for their life was called off.</summary>
    /// <param name="preparation">The way out.</param>
    /// <param name="danger">The low life or the too dangerous place.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public static async Task<bool> LeaveForAsync(this IActivityPreparation preparation, World.AutomationInterruptedException danger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(danger);
        if (danger is World.LowLifeException && preparation is ILifeExit life)
            return await life.ExitForLifeAsync(danger.Message, cancellationToken).ConfigureAwait(false);
        await preparation.ExitAndRetryAsync(danger.Message, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
