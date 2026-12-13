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

    // (IsAvoided went at stage 69, step 17, with the levelling's seam, its last caller: the Retreat's.)

    // (Stage 33 of docs/architecture.md: SellingTrip and GoRepairWhenBroken, with _nextBrokenCheck and _brokenSentToTown,
    // moved verbatim to the library's Town.TownTripCheck; its one caller, IsWanted, is the LootCollector's, so SellingTrip's
    // forwarder went; GoRepairWhenBroken's went at stage 69.)

    // (Stage 69, step 5: RepairsAffordable moved verbatim to the library's RepairService, the farming read on the FieldMode.)

    // (QuickReturn and RetreatAsync went at stage 69, step 20, with the QuestRunner and the agent's seam, their last
    // callers: the Retreat's.)
}
