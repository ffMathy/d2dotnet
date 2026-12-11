using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Travel ----

    // Stage 32 of docs/architecture.md: TravelTo and Travel moved verbatim to the library's Navigation.Traveler, each
    // branch of the loop an ITravelLeg in the same precedence (Bot.Navigation.cs builds them); the travel flag (was
    // _travelling) is the Traveler's, and the seams that found no way through (was _failedSeams) the NavigationMemory's.
    // Forwarders until stage 69.

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public void TravelTo(AreaId area, bool fight = true) => Traveler.TravelTo(area, fight);

    // (Stage 31: TakeWarp, SeamWalkable and CrossSeam moved verbatim to the library's Navigation.WarpTraveler and
    // SeamCrosser; stage 32: their one caller, Travel, is the Traveler's RouteLeg, so their forwarders went.)

    /// <summary>Enters a level warp near the map's spot <paramref name="around"/>, past what is in the way of it.</summary>
    // (Stage 31: moved verbatim to the library's Navigation.WarpTraveler, the lever, the trap door over it, standing on
    // it and a town portal over it its IWarpObstacleHandlers; a forwarder until stage 69.)
    public void EnterWarp(Point around, AreaId destination, Point? entry = null) => Warps.EnterWarp(around, destination, entry);

    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    private void ClearAround()
    {
        if (Retreating)
            return;
        var me = Player();
        DrinkIfNeeded(me);
        if (Enemies(me.Position, 8).Any())
            FightNearby(10);
    }

    // (Stage 31: WaitWhileIn, WaitForArea and WaitWhileLoading moved verbatim to the library's
    // Navigation.AreaTransitionWaiter; forwarders until stage 69.)
    public bool WaitForArea(AreaId area, int seconds) => Transitions.WaitForArea(area, seconds);

    // Waits for the loading screen between areas to go.
    internal void WaitWhileLoading() => Transitions.WaitWhileLoading();

    /// <summary>The act's town.</summary>
    // (Stage 32: the Traveler's, a forwarder until stage 69.)
    public AreaId Town => Traveler.Town;

    /// <summary>Runs back to the act's town without fighting (low life and nothing to drink), and heals there.</summary>
    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space every 3 seconds
    /// while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    public bool WaitThroughCinematic(AreaId area, int seconds = 300, Func<bool>? done = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var nextSkip = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (reader.ReadMainPlayer()?.Area == area || done?.Invoke() == true)
                return true;
            if (DateTime.UtcNow >= nextSkip && !reader.ReadMenus().NpcInteract && !reader.ReadMenus().LoadingScreen)
            {
                input.PressKey(0x20);
                nextSkip = DateTime.UtcNow.AddSeconds(3);
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(200), "WaitThroughCinematic");
        }

        return reader.ReadMainPlayer()?.Area == area;
    }
}
