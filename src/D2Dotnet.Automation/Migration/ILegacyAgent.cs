using D2Dotnet.Automation.Activities;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): what the GameAgent of stage 59 borrows beyond the quests' seams
// (ILegacyQuestSteps, ILegacyActQuests): the town visit as the SampleBot's --town run makes it (to town, the healer, the
// visit with the bot's own panels) and her town portal home. The SampleBot's Bot implements it; it goes when the town
// visit's composition and the town portal are the host's (stages 63 and 65).

/// <summary>What the GameAgent still borrows from the SampleBot's bot.</summary>
public interface ILegacyAgent
{
    /// <summary>To town when she is out, healed, then the town visit of <paramref name="profile"/>.</summary>
    Task VisitTownAsync(TownVisitProfile profile, CancellationToken cancellationToken = default);

    /// <summary>To town by town portal (cast, or one standing); true once in town.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default);
}
