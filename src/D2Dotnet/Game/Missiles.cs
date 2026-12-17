namespace D2Dotnet.Game;

/// <summary>
/// A missile unit: a bolt or arrow in flight, or something lying on the ground that hurts whoever stands in it (a fire
/// wall, burning ground, a meteor's flames).
/// </summary>
public sealed record Missile
{
    public UnitId Id { get; init; }

    /// <summary>The missiles.txt row (the unit's class).</summary>
    public int Class { get; init; }

    /// <summary>The missiles.txt <c>Missile</c> name (such as <c>firewall</c>), or null when the table is not known.</summary>
    public string? Name { get; init; }

    public Point Position { get; init; }

    /// <summary>
    /// True for fire that stays where it is (a fire missile whose velocity is 0 in missiles.txt): a fire wall, burning
    /// ground; to be stepped out of.
    /// </summary>
    public bool IsGroundFire { get; init; }

    /// <summary>The missiles.txt <c>EType</c> (<c>fire</c>, <c>ltng</c>...), empty when none or unknown.</summary>
    public string Element { get; init; } = "";

    /// <summary>The missiles.txt <c>Vel</c>: 0 for one that stays where it is made.</summary>
    public int Velocity { get; init; }

    /// <summary>True for lightning (a bolt, a beam, a nova's sparks).</summary>
    public bool IsLightning => Element.Equals("ltng", StringComparison.OrdinalIgnoreCase);
}

/// <summary>What missiles.txt says of a missile class.</summary>
/// <param name="Name">The <c>Missile</c> column.</param>
/// <param name="Velocity">The <c>Vel</c> column: 0 for one that stays where it is made.</param>
/// <param name="Element">The <c>EType</c> column (<c>fire</c>, <c>ltng</c>...), empty when it does no elemental damage.</param>
public sealed record MissileInfo(string Name, int Velocity, string Element)
{
    /// <summary>True for fire that stays where it is: <see cref="Velocity"/> 0 and <see cref="Element"/> fire.</summary>
    public bool IsGroundFire => Velocity == 0 && Element.Equals("fire", StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>Range</c> column: the frames it lives (25 a second), 0 when not given.</summary>
    public int Frames { get; init; }
}
