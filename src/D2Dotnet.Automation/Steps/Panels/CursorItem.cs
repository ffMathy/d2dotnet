using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// The item on the cursor, the signal every click on an item gives (.claude/rules/timings-from-the-game.md): a click that
// picks an item up, drops it, swaps it or wears it changes what the cursor holds, so the wait after it ends when that
// changed, not after a fixed time. (CubePanel's from the first; then the inventory, the imbue panel, the quest weapons,
// the gear worn and the runewords, each of which waited 200 to 600 ms a click.)
internal static class CursorItem
{
    /// <summary>The id of the item on the cursor, or null for none.</summary>
    public static UnitId? Held(GameReader reader) =>
        reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor)?.Id;

    /// <summary>
    /// Waits until the cursor holds something else than <paramref name="before"/>; false when <paramref name="cap"/>
    /// passed first (a click the game did not take: on nothing, or on an item that cannot go there).
    /// </summary>
    public static async Task<bool> ChangedAsync(IGameClock clock, GameReader reader, UnitId? before, TimeSpan cap, string why,
        CancellationToken cancellationToken) =>
        await clock.UntilAsync(() => Held(reader) != before, cap, why, cancellationToken).ConfigureAwait(false);
}
