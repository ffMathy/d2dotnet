namespace D2Dotnet.Automation.Steps;

/// <summary>
/// A mouse button held down for a while, as a player holds it: the right one for a skill that goes on until it is let go (an
/// Arctic Blast, an Inferno: <see cref="D2Dotnet.Data.SkillTrait.Held"/>), the left one where the game asks for a button held ("Hold
/// any button to skip" on a film). An input that offers it holds the button; with one that does not, it is clicked again and again.
/// </summary>
/// <remarks>
/// The default is the attached game's input, <c>WindowMessageInput</c>, passed on by <see cref="InstrumentedGameInput"/>; the
/// attack asks it of the registered <see cref="IGameInput"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IButtonHold"/></example>
public interface IButtonHold
{
    /// <summary>Presses the right button at the aim, standing still, and holds it until the result is disposed.</summary>
    IDisposable HoldRight();

    /// <summary>Holds the left button down at the aim for <paramref name="length"/>, then lets it go.</summary>
    /// <param name="length">How long it is held.</param>
    void HoldLeft(TimeSpan length);

    /// <summary>Lets go of the buttons and Shift the game may still take for held: no move is taken while it does.</summary>
    void LetGoOfHeld();

    /// <summary>Moves the cursor to the aim while the button is held: the skill turns with it.</summary>
    void FollowHeld();
}
