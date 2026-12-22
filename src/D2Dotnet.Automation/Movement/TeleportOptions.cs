namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the SampleBot's Bot.TeleportHop, TeleportReach and TeleportAcross, and the numbers of
// NextTeleport (the 4 within which the character is at a landing, the 10 s without a path, the last hop under 8 walked), with their
// comments.

/// <summary>How far one Teleport reaches and how a teleport path is followed (an options record, section 5.8).</summary>
public sealed record TeleportOptions
{
    /// <summary>
    /// How far along the path a travelling teleport goes: 22 never moved them (beyond its reach on screen); the moat's 16 did.
    /// </summary>
    public int Hop { get; init; } = 18;

    /// <summary>
    /// How far one Teleport reaches, measured (D2_TELERANGE, the Lost City): the cursor may be past the window's edges
    /// (the character landed 45 to 52 off, aimed so), but at 54 nothing. Kept within: 40 off.
    /// </summary>
    public float Reach { get; init; } = 40;

    /// <summary>
    /// How far across the screen one Teleport reaches: it stops at about 39 (dx - dy, 772 reference pixels: further, the character
    /// lands short). Kept within: 34 across.
    /// </summary>
    public int Across { get; init; } = 34;

    /// <summary>How near a landing the character has to stand to be at it (the path is then followed on from there).</summary>
    public int AtLandingWithin { get; init; } = 4;

    /// <summary>How long a target with no way by teleport is not looked for again.</summary>
    public TimeSpan NoPathMemory { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The last hop shorter than this is walked.</summary>
    public int WalkLastHopUnder { get; init; } = 8;
}
