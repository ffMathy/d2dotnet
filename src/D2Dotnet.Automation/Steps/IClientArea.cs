namespace D2Dotnet.Automation.Steps;

// Stage 21 of the architecture's migration: the panels (Steps.Panels) place their clicks within the game window's client area,
// which only the Windows project can read (GameWindow implements this). The OS-neutral panels take this instead.

/// <summary>Where the game window's client area is on screen.</summary>
/// <remarks>The default is D2Dotnet.Automation.Windows' <c>GameWindow</c>, registered with the attached game.</remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IClientArea"/></example>
public interface IClientArea
{
    /// <summary>The client area on screen: its top-left corner and size, in pixels.</summary>
    (int X, int Y, int Width, int Height) ClientArea();
}
