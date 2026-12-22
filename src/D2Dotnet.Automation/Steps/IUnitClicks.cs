using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Stage 69 of the architecture's migration (step 2): the SampleBot's ClickTargets behind one role. The Windows implementation is
// D2Dotnet.Automation.Windows.UnitClicks: with the hook in the game every unit is clicked through its memory (written in
// as the game's hovered unit while the click goes), and the screen is searched only without the hook, or when a click
// asks for it (their corpse's last try).

/// <summary>Clicks units: a monster, a warp, a door, a chest, an NPC, an item, their corpse.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>UnitClicks</c>, over the <see cref="IUnitTargeter"/>, registered
/// with the attached game.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IUnitClicks"/></example>
public interface IUnitClicks
{
    /// <summary>
    /// Clicks <paramref name="unit"/>: through the game's memory with the hook in (always true), else once the game says
    /// it is under the cursor at its kind's point, the point learned first (one search) when the known one is not on it.
    /// False when it could not be found under the cursor at all.
    /// </summary>
    /// <param name="unit">The unit, with its kind, data point and where a search starts.</param>
    /// <param name="onScreen">
    /// Found on the screen even with the hooks (the hovered unit written over took no effect on the Worldstone Keep's
    /// entrance: three clicks, still on Arreat Summit).
    /// </param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> ClickAsync(UnitRef unit, bool onScreen = false, CancellationToken cancellationToken = default);

    /// <summary>Clicks <paramref name="unit"/> through the game's memory; refused without the hook in the game.</summary>
    /// <param name="unit">The unit.</param>
    /// <param name="right">The right button, else the left.</param>
    /// <param name="aim">Where the click aims, in original pixels from the unit's spot (else the targeter's own).</param>
    /// <param name="cancellationToken">Ends the click's waits early.</param>
    Task InteractAsync(UnitRef unit, bool right = false, (int X, int Y)? aim = null, CancellationToken cancellationToken = default);
}

/// <summary>Clicks one unit again and again, held as the hovered one all the while (through the game's memory).</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>UnitClicks</c>. Beside an <see cref="IUnitClicks"/>; without it the single
/// clicks are made one after another.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IRepeatedUnitClicks"/></example>
public interface IRepeatedUnitClicks
{
    /// <summary>
    /// Clicks <paramref name="unit"/> again and again, as fast as the input goes, until <paramref name="done"/> (asked before
    /// every click) or for <paramref name="atMost"/>: for one a click too many does no harm on and a click too early does
    /// nothing on (a portal still rising). The clicks made.
    /// </summary>
    /// <param name="unit">The unit.</param>
    /// <param name="done">Whether it has worked (the area changes).</param>
    /// <param name="atMost">How long to go on.</param>
    /// <param name="cancellationToken">Ends it early.</param>
    Task<int> InteractUntilAsync(UnitRef unit, Func<bool> done, TimeSpan atMost, CancellationToken cancellationToken = default);
}

/// <summary>
/// Told of each unit made the game's hovered unit for a click, before the click (an input that writes down what it sends,
/// the SampleBot's <c>--record</c>).
/// </summary>
/// <remarks>No default: <see cref="RecordedGameInput"/> is one, when the attached game records.</remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="ITargetObserver"/></example>
public interface ITargetObserver
{
    /// <summary>The unit <paramref name="id"/> of <paramref name="type"/> is about to be clicked through memory.</summary>
    /// <param name="type">The unit's type.</param>
    /// <param name="id">The unit.</param>
    void Targeted(UnitType type, UnitId id);
}
