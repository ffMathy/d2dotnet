using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class Bot
{
    // ---- Moving ----

    /// <summary>
    /// Names spots as a player would (stage 69, step 3: the library's SpotDescriber, registered by AddD2Automation; was
    /// Describe's body here).
    /// </summary>
    public D2Dotnet.Automation.Diagnostics.SpotDescriber Spots => field ??= _services.GetRequiredService<D2Dotnet.Automation.Diagnostics.SpotDescriber>();

    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    // (Stage 69, step 3: the SpotDescriber's; a forwarder while the walk's seam calls it.)
    public string Describe(Point at) => Spots.Describe(at);

    // (Stage 30 of docs/architecture.md: WalkTo and WalkToCore, with MonstersOnWay and Danger, moved verbatim to the
    // library's Navigation.Walker, the chores at each step to its interjections; the forwarder went at stage 69.)

    /// <summary>Where the walk (Walker.WalkToAsync) is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo => Walker.WalkingTo;

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    // (Stage 28 of docs/architecture.md: the WalkMobility's.)
    public const int TileSubtiles = WalkMobility.TileSubtiles;

    // (Stage 28: FollowPath and MoveTo moved verbatim to the library's WalkMobility; the forwarders went at stage 69.)

    // ---- Exploring ----

    // (Stage 31 of docs/architecture.md: ExploreLevel and RoomCentre, with the spots passed on the way (_passed), moved
    // verbatim to the library's Navigation.LevelExplorer; the forwarders went at stage 69.)

    /// <summary>The walkable grid of the player's level, made once per level.</summary>
    // (Stage 69: GridHere, _grid, the live collision (_liveRead, _liveLogged, OverlayLiveCollision) and StallFlags moved
    // verbatim to the library's World.WorldGrid; a forwarder while the seams call it.)
    public MapGrid GridHere() => Grid.GridHere(Player().Area);

    // (Stage 69, step 3: StallInput, what the game makes of the bot's input while a walk stalls, moved verbatim to the
    // library's StallDiagnostics, Bot.Diagnostics.cs's Stalls.)

    // How far a monster coming at her along the way is fought from, in subtiles (further than FightRange).
    // (Stage 34 of docs/architecture.md: the threats on the way are the library's World.ThreatTracker, Bot.Combat.cs.)
    private const int OncomingRange = ThreatTracker.OncomingRange;

    /// <summary>The monsters ahead of her on the way to <paramref name="target"/> that are coming at her.</summary>
    private List<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path) => Threats.Oncoming(me, target, path);

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where she can, past the packs; fighting only what hems her in), for
    /// a boss whose place the level gives.
    /// </summary>
    public async Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        // (Stage 32: the travel flag is the Traveler's.)
        using (Traveler.AsTraveller())
            await Walker.WalkToAsync(GridHere(), target, arriveWithin, fight: true, until, cancellationToken: cancellationToken);
    }
}
