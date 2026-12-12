namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 11) of docs/architecture.md: the panel's naming of a spot the walk asked of the SampleBot's bot through
// ILegacyWalk.Describe (Bot.Describe, the SpotDescriber's). A role, so the walk's tests name the spot rather than read
// the act's map.

/// <summary>Names a spot as a player would, for the panel.</summary>
public interface ISpotDescriber
{
    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    /// <param name="at">The spot, in subtiles.</param>
    string Describe(Point at);
}
