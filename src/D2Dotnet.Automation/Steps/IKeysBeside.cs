namespace D2Dotnet.Automation.Steps;

/// <summary>
/// Keys that need no aim, no hover and no Shift (a belt's potion), sent beside whatever else is being sent: a potion is
/// drunk while a cast is under way, as a player drinks while casting. An input that offers it lets them past its one
/// writer at a time; an input that does not sends them as any other key.
/// </summary>
/// <remarks>
/// The default is the attached game's input, <c>WindowMessageInput</c>, passed on by <see cref="InstrumentedGameInput"/>; the
/// <c>PotionDrinker</c> asks it of the registered <see cref="IGameInput"/>. (09:51, 17 December 2026, the Hell
/// Stony Tomb: the survival watch's potions waited behind a cast's send that never ended, the bot's own input lock, and the character
/// died at full belts.)
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IKeysBeside"/></example>
public interface IKeysBeside
{
    /// <summary>
    /// Presses <paramref name="virtualKey"/> now, beside any other send; only a click with Shift held for it (which would turn
    /// a belt's potion into the mercenary's) is let finish first.
    /// </summary>
    /// <param name="virtualKey">The key, as a Windows virtual-key code.</param>
    void PressBeside(int virtualKey);
}
