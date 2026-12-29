using D2Dotnet.Maps;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>What a mark on the minimap stands for, the ones drawn over the others last.</summary>
internal enum MinimapKind
{
    Exit,
    Waypoint,
    Chest,
    Shrine,
    Portal,
    Npc,
    Friend,
    Monster,
    Champion,
    Unique,
}

/// <summary>One mark on the minimap.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="At">Where, in world subtiles.</param>
/// <param name="Name">What is written beside it; null: nothing.</param>
internal readonly record struct MinimapMark(MinimapKind Kind, Point At, string? Name = null);

/// <summary>What one frame of the minimap shows, in world subtiles.</summary>
internal sealed record MinimapScene
{
    /// <summary>The level the character is in; null: its map is not made yet.</summary>
    public MapLevel? Level { get; init; }

    /// <summary>The outdoor levels that border on it, drawn dimmer where they show.</summary>
    public IReadOnlyList<MapLevel> Beside { get; init; } = [];

    /// <summary>The level's name, as the game writes it.</summary>
    public string Name { get; init; } = "";

    /// <summary>Where the character stands.</summary>
    public Point Me { get; init; }

    /// <summary>The path walked now, the destination last.</summary>
    public IReadOnlyList<Point> Walk { get; init; } = [];

    /// <summary>The teleport path followed now: where the character stands, then each landing.</summary>
    public IReadOnlyList<Point> Teleports { get; init; } = [];

    /// <summary>How much of the ground it shows, in subtiles one way and the other from top to bottom.</summary>
    public float Shown { get; init; } = MinimapZoom.Nearest;

    /// <summary>What is marked on it.</summary>
    public IReadOnlyList<MinimapMark> Marks { get; init; } = [];

    /// <summary>Whether it draws the same picture as <paramref name="other"/>.</summary>
    public bool SameAs(MinimapScene? other) =>
        other is not null && ReferenceEquals(Level, other.Level) && Name == other.Name && Me == other.Me && Shown == other.Shown
        && Walk.SequenceEqual(other.Walk) && Teleports.SequenceEqual(other.Teleports) && Marks.SequenceEqual(other.Marks);
}
