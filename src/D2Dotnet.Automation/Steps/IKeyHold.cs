namespace D2Dotnet.Automation.Steps;

/// <summary>
/// A key held down for a while, as a player holds it: what the game asks for where a press is not enough ("Hold any button
/// to skip" on a cinematic). An input that offers it holds the key; one that does not is pressed instead.
/// </summary>
/// <remarks>
/// The default is the attached game's input, <c>WindowMessageInput</c>, passed on by <see cref="InstrumentedGameInput"/>; the
/// cinematics ask it of the registered <see cref="IGameInput"/>. (Harrogath, 19 December 2026: Space pressed every 3 s for five
/// minutes, and the Act 5 cinematic, which skips only for a held key, played on until the stuck watch stopped the bot.)
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IKeyHold"/></example>
public interface IKeyHold
{
    /// <summary>Holds <paramref name="virtualKey"/> down for <paramref name="length"/>, then lets it go.</summary>
    /// <param name="virtualKey">The key, as a Windows virtual-key code.</param>
    /// <param name="length">How long it is held.</param>
    void HoldKey(int virtualKey, TimeSpan length);
}
