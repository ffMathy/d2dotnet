using System.Collections.Concurrent;

namespace D2Dotnet.Automation.Learned;

/// <summary>
/// Where to click, learned by trying while the bot runs: the point of each kind of unit's selection box (in the original game's pixels from
/// its spot), and how far above each NPC's feet their dialog's Trade row is (pixels at a height of 720).
/// </summary>
public sealed class LearnedClicks
{
    private readonly ConcurrentDictionary<string, (int X, int Y)> _points = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<MonsterId, int> _heights;

    /// <summary>Nothing learned yet but <paramref name="tradeHeights"/>.</summary>
    /// <param name="tradeHeights">Heights known before any is learned (a learned one replaces its NPC's).</param>
    public LearnedClicks(IReadOnlyDictionary<MonsterId, int>? tradeHeights = null) => _heights = new(tradeHeights ?? new Dictionary<MonsterId, int>());

    /// <summary>The point learned for a kind of unit ("Object:64", "Warp:14", "Item", "Corpse"); false before.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="point">The point.</param>
    public bool TryGetClickPoint(string kind, out (int X, int Y) point) => _points.TryGetValue(kind, out point);

    /// <summary>A click at <paramref name="point"/> took a unit of <paramref name="kind"/>.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="point">The point.</param>
    public void SetClickPoint(string kind, (int X, int Y) point) => _points[kind] = point;

    /// <summary>The height of Trade in the menu of <paramref name="npc"/>; false before it is known.</summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="height">The height.</param>
    public bool TryGetTradeHeight(MonsterId npc, out int height) => _heights.TryGetValue(npc, out height);

    /// <summary>A click <paramref name="height"/> above the feet of <paramref name="npc"/> took Trade.</summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="height">The height.</param>
    public void SetTradeHeight(MonsterId npc, int height) => _heights[npc] = height;
}
