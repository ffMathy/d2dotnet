namespace D2Dotnet.Automation.Steps;

// Stage 69 (step 20) of the architecture's migration: the aim's calibration the goal's first preparation asks (was
// Bot.Calibrate). The Windows implementation is D2Dotnet.Automation.Windows.GameWindowAim, which this OS-neutral project
// cannot name.

/// <summary>Checks the aim at the game's window.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>GameWindowAim</c>, registered with the attached game.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IAimCalibration"/></example>
public interface IAimCalibration
{
    /// <summary>
    /// Checks the screen mapping by aiming at a nearby unit and reading back what the game hovers, and finds how far above a
    /// unit's feet to aim.
    /// </summary>
    void Calibrate();
}
