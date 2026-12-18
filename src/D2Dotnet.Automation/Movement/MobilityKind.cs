namespace D2Dotnet.Automation.Movement;

/// <summary>What kind of move a mobility makes (.claude/rules/roles-and-registration.md).</summary>
public enum MobilityKind
{
    /// <summary>On foot: always there.</summary>
    Walk,

    /// <summary>A jump to a spot over walls, water and the void (Teleport, Blade Warp).</summary>
    Blink,

    /// <summary>A rush along a line (Charge, Leap Attack).</summary>
    Dash,
}
