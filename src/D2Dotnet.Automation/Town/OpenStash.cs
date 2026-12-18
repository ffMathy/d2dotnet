using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>The stash opened on its personal tab, the inventory beside it: true when it opened.</summary>
public sealed record OpenStash : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => "opening the stash";

    /// <inheritdoc/>
    // (A walk to the bank from anywhere in town and the click: some 3 s at most when nothing is in the way.)
    public TimeSpan Budget => TimeSpan.FromSeconds(3);
}

/// <summary>Opens the stash for <see cref="OpenStash"/>.</summary>
public static class OpenStashHandler
{
    /// <summary>Opens it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(OpenStash command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.OpenStashAsync(cancellationToken);
    }
}
