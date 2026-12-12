using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // (Stage 69, step 5: ExitAndRetryAsync moved verbatim to the library's GameSessionManager, the TownHealer through Lazy.)

    /// <summary>True while an area is avoided (the character had to leave it twice in a row): the Retreat's (stage 26).</summary>
    public bool IsAvoided(AreaId area) => Retreater.IsAvoided(area);

    // (Stage 33 of docs/architecture.md: SellingTrip and GoRepairWhenBroken, with _nextBrokenCheck and _brokenSentToTown,
    // moved verbatim to the library's Town.TownTripCheck; its one caller, IsWanted, is the LootCollector's, so SellingTrip's
    // forwarder went; GoRepairWhenBroken's went at stage 69.)

    // (Stage 69, step 5: RepairsAffordable moved verbatim to the library's RepairService, the farming read on the FieldMode.)

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back (the Retreat's).</summary>
    public bool QuickReturn
    {
        get => Retreater.QuickReturn;
        set => Retreater.QuickReturn = value;
    }

    /// <summary>
    /// To town for <paramref name="reason"/>, by portal or on foot, and healed; a second retreat from the same area within
    /// three minutes avoids it for ten (stage 26: the library's <see cref="D2Dotnet.Automation.Survival.Retreat"/>).
    /// </summary>
    public Task RetreatAsync(string reason, CancellationToken cancellationToken = default) => Retreater.ToTownAsync(reason, cancellationToken: cancellationToken);
}
