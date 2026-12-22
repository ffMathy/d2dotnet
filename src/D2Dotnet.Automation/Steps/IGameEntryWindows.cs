using D2Dotnet.Screen;

namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The game's window before the character is in a game (the title screen, the character selection), which the game's entry plays
/// on: each step there opens the window as it is then, with an input of its own to it. Implemented by
/// D2Dotnet.Automation.Windows over the attached game.
/// </summary>
/// <remarks>The default is D2Dotnet.Automation.Windows', registered with the attached game.</remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IGameEntryWindows"/></example>
public interface IGameEntryWindows
{
    /// <summary>Whether the game is only looked at (no hook, every send refused): nothing is entered then.</summary>
    bool IsReadOnly { get; }

    /// <summary>The game's window as it is now, with an input to it.</summary>
    GameEntryWindow Open();

    /// <summary>
    /// A picture of the game, its window looked for now (it may throw an <see cref="IOException"/>, an
    /// <see cref="InvalidOperationException"/> or a <see cref="System.ComponentModel.Win32Exception"/>).
    /// </summary>
    Screenshot Capture();
}

/// <summary>The game's window while a game is being entered.</summary>
/// <param name="Area">Its client area.</param>
/// <param name="Input">The input to it.</param>
/// <param name="Capture">Takes a picture of it (it may throw, as <see cref="IGameEntryWindows.Capture"/>).</param>
public sealed record GameEntryWindow(IClientArea Area, IGameInput Input, Func<Screenshot> Capture);
