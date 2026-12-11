using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;
using D2Dotnet.Automation.World;

internal sealed partial class Bot
{
    // ---- Travel ----

    // Stage 32 of docs/architecture.md: TravelTo and Travel moved verbatim to the library's Navigation.Traveler, each
    // branch of the loop an ITravelLeg in the same precedence (Bot.Navigation.cs builds them); the travel flag (was
    // _travelling) is the Traveler's, and the seams that found no way through (was _failedSeams) the NavigationMemory's.
    // Forwarders until stage 69.

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) => Traveler.TravelToAsync(area, fight, cancellationToken: cancellationToken);

    // (Stage 31: TakeWarp, SeamWalkable and CrossSeam moved verbatim to the library's Navigation.WarpTraveler and
    // SeamCrosser; stage 32: their one caller, Travel, is the Traveler's RouteLeg, so their forwarders went.)

    // (Stage 31: EnterWarp is the library's Navigation.WarpTraveler, the lever, the trap door over it, standing on it and a
    // town portal over it its IWarpObstacleHandlers; its forwarder went at stage 69.)

    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    private async Task ClearAroundAsync(CancellationToken cancellationToken)
    {
        if (Retreating)
            return;
        var me = Player();
        await DrinkIfNeededAsync(me, cancellationToken: cancellationToken);
        if (Enemies(me.Position, 8).Any())
            await FightNearbyAsync(10, cancellationToken: cancellationToken);
    }

    // (Stage 31: WaitWhileIn, WaitForArea and WaitWhileLoading moved verbatim to the library's
    // Navigation.AreaTransitionWaiter; WaitForArea's forwarder went at stage 69.)

    // Waits for the loading screen between areas to go.
    internal Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default) => Transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken);

    /// <summary>The act's town.</summary>
    // (Stage 32: the Traveler's, a forwarder until stage 69.)
    public AreaId Town => Traveler.Town;

    // (Stage 33: WaitThroughCinematic is the library's Interaction.Cinematics; its forwarder went at stage 69.)
}
