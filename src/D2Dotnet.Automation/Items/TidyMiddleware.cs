using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Panels;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The middleware of <see cref="ILeavesTidy"/>: when the command ends, however it ends, their cursor is emptied and the game's
/// panels are closed, so nothing held is dropped by the next click and no panel lies where a walk would click.
/// </summary>
public static class TidyMiddleware
{
    /// <summary>Empties their cursor, then closes the panels.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cursor">What empties their cursor.</param>
    /// <param name="panels">What closes the panels.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task FinallyAsync(ILeavesTidy command, ICursorClearer cursor, PanelCloser panels, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        await cursor.ClearCursorAsync(cancellationToken).ConfigureAwait(false);
        panels.ClosePanels();
    }
}
