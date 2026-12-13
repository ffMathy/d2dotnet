using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Migration;

// Stage 59 of docs/architecture.md: what the library's GameAgent borrows beyond the quests' seams: the town visit as the
// --town run makes it (Program.cs: to town when out, the healer, the visit with a panel set of its own) and her town
// portal home. A seam until the host builds the agent (stage 65).
internal sealed partial class Bot : ILegacyAgent
{
    async Task ILegacyAgent.VisitTownAsync(TownVisitProfile profile, CancellationToken cancellationToken)
    {
        var ui = NewUi();
        if (Player().Area != Town)
            await TravelToAsync(Town, cancellationToken: cancellationToken);
        await HealInTownAsync(cancellationToken: cancellationToken);
        await TownTasks.VisitAsync(profile, ui, cancellationToken: cancellationToken);
    }

    // (Stage 63: the town portal is asynchronous, awaited by the agent.)
    Task<bool> ILegacyAgent.TownPortalHomeAsync(string why, CancellationToken cancellationToken) => TownPortal.TownPortalHomeAsync(why, cancellationToken);
}
