namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 11) of the architecture's migration: the panel's naming of a spot the walk asked of the SampleBot's bot through
// ILegacyWalk.Describe (Bot.Describe, the SpotDescriber's). A role, so the walk's tests name the spot rather than read
// the act's map.

/// <summary>Names a spot as a player would, for the panel.</summary>
/// <remarks>
/// Default <see cref="SpotDescriber"/>: what is there (an NPC, an object, an item, a monster), else what the map
/// has near it, else the level. Register one of your own before <c>AddD2Automation</c>, and every consumer takes
/// it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="ISpotDescriber"/></example>
public interface ISpotDescriber
{
    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    /// <param name="at">The spot, in subtiles.</param>
    string Describe(Point at);
}
