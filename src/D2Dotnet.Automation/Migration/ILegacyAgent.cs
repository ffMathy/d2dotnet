using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): what the GameAgent of stage 59 borrows beyond the quests' seams
// (ILegacyQuestSteps, ILegacyActQuests, retired at stage 69, steps 15 and 16): the town visit as the SampleBot's --town run makes it (to town, the healer, the
// visit with the bot's own panels) and her town portal home; and (stage 67, for `d2dotnet run home` and `run visit`) her
// retreat to town and healing there. The SampleBot's Bot implements it; it goes when the town visit's composition, the
// town portal and the retreat are the host's (stage 69).

/// <summary>What the GameAgent still borrows from the SampleBot's bot.</summary>
public interface ILegacyAgent
{
    /// <summary>To town when she is out, healed, then the town visit of <paramref name="profile"/>.</summary>
    Task VisitTownAsync(TownVisitProfile profile, CancellationToken cancellationToken = default);

    /// <summary>To town by town portal (cast, or one standing); true once in town.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default);

    /// <summary>To town by the retreat (a town portal, or the way back), healed there, for <paramref name="reason"/>.</summary>
    /// <remarks>(Stage 67: the run probes' way home, the bot's own retreat.)</remarks>
    Task RetreatAsync(string reason, CancellationToken cancellationToken = default);
}
