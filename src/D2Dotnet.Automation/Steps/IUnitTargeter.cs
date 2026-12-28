using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Stage 18 of the architecture's migration: what the SampleBot's ClickTargets did, behind one role. With the hook in the game a
// unit is clicked through its memory (D2Dotnet.Automation.Windows.MemoryUnitTargeter, was ClickTargets.Interact);
// without one it is searched for on the screen (ScreenSearchTargeter, was ClickTargets.Click's search), and only then.
// Asynchronous from stage 60 (InteractAsync, as section 5.2 has it): the click's waits are awaited on the clock.

/// <summary>Which mouse button a click on a unit is.</summary>
public enum MouseButton
{
    /// <summary>The left button: take, open, talk, enter.</summary>
    Left,

    /// <summary>The right button.</summary>
    Right,
}

/// <summary>A unit to click, as the targeters need it.</summary>
/// <param name="Type">The unit type the game reports when the unit is hovered.</param>
/// <param name="Id">The unit.</param>
/// <param name="Position">Where it is (world subtiles); the click aims from there.</param>
/// <param name="Kind">
/// Its kind for the points learned on the screen ("Object:64", "Warp:14", "Item", "Corpse"); empty when the unit is only
/// ever clicked through memory.
/// </param>
/// <param name="ClickPoint">The kind's point from the game data (objects.txt's and lvlwarp.txt's selection boxes), in
/// the original game's pixels from the spot, or null when it has none.</param>
/// <param name="SearchFrom">Where a search on the screen starts, in original pixels from the spot.</param>
public readonly record struct UnitRef(UnitType Type, UnitId Id, Point Position, string Kind = "",
    (int X, int Y)? ClickPoint = null, (int X, int Y) SearchFrom = default);

/// <summary>Clicks a unit: by writing it in as the game's hovered unit while the click goes, when the hook is in.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>MemoryUnitTargeter</c>: the unit written in as the game's hovered
/// unit while the click goes, so the click lands on it wherever the cursor is. Only without the hook is it the
/// <c>ScreenSearchTargeter</c>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IUnitTargeter"/></example>
public interface IUnitTargeter
{
    /// <summary>
    /// Clicks <paramref name="unit"/> with <paramref name="button"/>. False when the unit could not be found to click
    /// (a search on the screen that found it under no point); a click through memory always goes.
    /// </summary>
    /// <param name="unit">The unit.</param>
    /// <param name="button">The button.</param>
    /// <param name="aim">Where the click aims, in original pixels from the unit's spot (else the targeter's own).</param>
    /// <param name="cancellationToken">Ends the click's waits early.</param>
    Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, (int X, int Y)? aim = null,
        CancellationToken cancellationToken = default);

    /// <summary>Holds the hover on a unit for a burst of casts; dispose to release. Without the hook, nothing is held.</summary>
    IDisposable Hold(UnitRef unit);

    /// <summary>
    /// Holds no unit as hovered, whatever is under the cursor, for a cast at the ground; dispose to release. Null: it cannot (without the hook the
    /// game picks the hovered unit from the cursor alone).
    /// </summary>
    IDisposable? HoldNone() => null;

    /// <summary>
    /// Whether a unit is held as hovered now, or about to be: a cast at the ground made meanwhile (a hop away in the middle of an attack) goes at it unless
    /// <see cref="HoldNone"/> is held over it. False without the hook.
    /// </summary>
    bool Holds => false;
}
