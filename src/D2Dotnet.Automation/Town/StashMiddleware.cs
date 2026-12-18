using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>The middleware of <see cref="INeedsStash"/>: the stash opened before the command, which is refused when it will not open.</summary>
public static class StashMiddleware
{
    /// <summary>Opens the stash.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task BeforeAsync(INeedsStash command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stash);
        if (!await stash.OpenStashAsync(cancellationToken).ConfigureAwait(false))
            throw new CommandRefusedException($"{(command as ITellsPanel)?.Doing ?? command.GetType().Name}: the stash would not open.");
    }
}
