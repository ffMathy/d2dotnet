using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;

// Stage 59 of docs/architecture.md: what the library's GameAgent borrows beyond the quests' seams: the town visit as the
// --town run makes it (Program.cs: to town when out, the healer, the visit with a panel set of its own) and her town
// portal home. A seam until the host builds the agent (stage 65).
internal sealed partial class Bot : ILegacyAgent
{
    void ILegacyAgent.VisitTown(TownVisitProfile profile)
    {
        var ui = NewUi();
        if (Player().Area != Town)
            TravelTo(Town);
        HealInTown();
        VisitTown(profile, ui);
    }

    // (Stage 63: the town portal is asynchronous, awaited by the agent.)
    Task<bool> ILegacyAgent.TownPortalHomeAsync(string why, CancellationToken cancellationToken) => TownPortal.TownPortalHomeAsync(why, cancellationToken);
}
