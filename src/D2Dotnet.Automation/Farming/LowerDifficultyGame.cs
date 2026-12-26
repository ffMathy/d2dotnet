using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Farming;

// A short game in an easier difficulty for one errand, and back: what the trips for a runeword's base and for a weapon share.
internal static class LowerDifficultyGame
{
    internal static async Task ThereAndBackAsync(this INewGames games, GameReader reader, StepScope steps, Difficulty home, Difficulty lower, Func<Task> there,
        CancellationToken cancellationToken)
    {
        try
        {
            await games.NewGameAsync(lower, cancellationToken).ConfigureAwait(false);
            if (reader.ReadMapContext()?.Difficulty != lower)
                return;
            await steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
            await there().ConfigureAwait(false);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && reader.ReadMapContext()?.Difficulty != home)
                await games.NewGameOnAsync(home, cancellationToken).ConfigureAwait(false);
        }
    }
}
