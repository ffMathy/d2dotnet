using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Automation.World;

// Stage 28 of docs/architecture.md: the movement is the library's. TeleportTo, TimedTeleport and the hop telemetry are
// its TeleportMobility, CanTeleportBy, NextTeleport and the teleport path's caches (_teleportPath, _noTeleportPath,
// _badLandings) its TeleportPlanner, FollowPath and MoveTo its WalkMobility (Bot.Walk.cs), all moved verbatim; DefaultMovement
// is the IMovement stage 29 swaps the copies of "teleport, else walk" for. The members here forward (deleted at stage 69);
// what the movement still borrows from the bot is the seam ILegacyMovement, implemented below.
internal sealed partial class Bot : ILegacyMovement
{
    private TeleportPlanner? _teleportPlanner;
    private TeleportMobility? _teleporting;
    private WalkMobility? _walking;
    private LeapMobility? _leaping;
    private BladeWarpMobility? _bladeWarping;
    private DefaultMovement? _movement;
    private IReadOnlyList<IMobility>? _mobilities;

    /// <summary>The teleport path to a target, followed landing by landing.</summary>
    public TeleportPlanner TeleportPaths => _teleportPlanner ??= new TeleportPlanner(this, window, Clock,
        teleportOptions ?? new TeleportOptions(), new BotLogger<TeleportPlanner>());

    /// <summary>Teleport: the cast, each hop of a trip timed.</summary>
    public TeleportMobility Teleporting => _teleporting ??= new TeleportMobility(this, Caster, input, reader, Clock,
        castTiming ?? new CastTiming(), new BotLogger<TeleportMobility>());

    /// <summary>On foot: along a path, or straight at a spot.</summary>
    public WalkMobility Walking => _walking ??= new WalkMobility(this, input, () => Keys, reader, Clock, BotDiagnostics.Reporter,
        new BotLogger<WalkMobility>());

    /// <summary>
    /// Leap (stage 46 of docs/architecture.md): a Barbarian's jump, out of a danger and when a walk did not get her there;
    /// unused by a class without the skill.
    /// </summary>
    public LeapMobility Leaping => _leaping ??= new LeapMobility(this, Caster, input, Clock, new BotLogger<LeapMobility>());

    /// <summary>
    /// Blade Warp (stage 50 of docs/architecture.md): a Warlock's blink from 18, with a melee weapon in her hand; unused by
    /// a class without the skill.
    /// </summary>
    public BladeWarpMobility BladeWarping => _bladeWarping ??= new BladeWarpMobility(this, Caster, input, reader, Clock,
        castTiming ?? new CastTiming(), WeaponSkills.CanCast, new BotLogger<BladeWarpMobility>());

    /// <summary>The blinks the walk hops with, the first she can use: Teleport, then Blade Warp (stage 50).</summary>
    public IReadOnlyList<CastBlinkMobility> Blinks => [Teleporting, BladeWarping];

    /// <summary>Moves with the best usable mobility: a teleport, else a walk.</summary>
    public IMovement Movement => _movement ??= new DefaultMovement(this, Mobilities);

    /// <summary>
    /// Her ways of moving (stage 41 of docs/architecture.md: the one list the movement, the hidden wall's handler and the
    /// keys bound read): Teleport and the walk; since stage 46 Leap too (a Barbarian's: none can use it without the skill,
    /// and a skill she does not have is skipped when the keys are bound); since stage 50 Blade Warp (a Warlock's, the same).
    /// </summary>
    public IReadOnlyList<IMobility> Mobilities => _mobilities ??= [Teleporting, BladeWarping, Leaping, Walking];

    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once she has moved; false when she cannot cast it or
    /// did not move. Fleeing, the mana kept for the fight is spent on it too (see <see cref="CanCast"/>).
    /// </summary>
    public Task<bool> TeleportToAsync(Point point, bool quick = false, bool raw = false, bool fleeing = false, CancellationToken cancellationToken = default) =>
        Teleporting.TeleportToAsync(point, quick, raw, fleeing, cancellationToken: cancellationToken);

    // (Stage 61: the hop is asynchronous and adds to a StrongBox; stage 64: the box is the caller's, as an async method
    // takes no ref.)
    private Task<bool> TimedTeleportAsync(Point to, System.Runtime.CompilerServices.StrongBox<double> ms, bool raw = false, CancellationToken cancellationToken = default) =>
        Teleporting.TimedTeleportAsync(to, ms, raw, cancellationToken: cancellationToken);

    // How far along the path a travelling teleport goes: 22 never moved her (beyond its reach on screen); the moat's 16 did.
    // (Stage 28: TeleportOptions.Hop.)
    private int TeleportHop => TeleportPaths.Options.Hop;

    /// <summary>The teleport path she follows now (where she stands first, then each landing), for the overlay.</summary>
    public IReadOnlyList<Point> TeleportRoute => TeleportPaths.Route;

    /// <summary>When <see cref="TeleportRoute"/> was set.</summary>
    public DateTime TeleportRouteAt => TeleportPaths.RouteAt;

    // Teleporting along the way: a caster with Teleport and the mana for a cast, not fleeing, not in a town (where
    // no skill can be cast: thirteen casts on the way out of the Pandemonium Fortress, each then walked); travelling,
    // exploring and levelling alike. (Levelling teleported only with no monster within 20, and walked most of each
    // trip; what is within reach of a fight is fought before every hop all the same, and what a landing shows is
    // gone after next.)
    // (Stage 41 of docs/architecture.md: the movement's Can(Blink), Teleport's CanUse: out of town with the mana for a cast.)
    private bool TeleportTravel(MainPlayer me) =>
        // (As long as there is the mana for a cast: low mana is no reason to walk; it comes back on its own, no potion
        // drunk for teleporting.)
        !Retreating && Movement.Can(MobilityKind.Blink, new MoveContext(me));

    // ---- ILegacyMovement ----

    MainPlayer ILegacyMovement.Player() => Player();

    bool ILegacyMovement.CanCast(MainPlayer player, SkillId skill, bool fleeing) => CanCast(player, skill, fleeing);

    Task ILegacyMovement.SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken) => SkillKeyFailedAsync(skill, cancellationToken);

    (int X, int Y) ILegacyMovement.Aim(Point player, Point target, int aimHeight) => Aim(player, target, aimHeight);

    (int X, int Y) ILegacyMovement.ToScreen(Point player, Point target) => ScreenAim.ToScreen(player, target);

    // (Stage 69, step 3: the AreaArrivalGuard's, was Bot.NoteFirstMove.)
    void ILegacyMovement.NoteFirstMove(AreaId area, string how) => Heart.Arrival.NoteFirstMove(area, how);

    // (Stage 63: the survival check awaited by the walk, the pick-up and the object click.)
    Task ILegacyMovement.DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken) => DrinkIfNeededAsync(player, cancellationToken);

    MapGrid ILegacyMovement.GridHere() => GridHere();

    IEnumerable<Monster> ILegacyMovement.Enemies(Point from, int range) => Enemies(from, range);

    void ILegacyMovement.NoteHitWhileWalking() => Walker.NoteHitWhileWalking();

    string ILegacyMovement.StallFlags(Point from, Point to) => Grid.StallFlags(Player().Area, from, to);

    // (Stage 69, step 3: the StallDiagnostics', the hook's counts taken at the call as before.)
    Func<MainPlayer, string> ILegacyMovement.WatchInput() => Stalls.Watch();

    void ILegacyMovement.ClosePanels() => ClosePanels();

    // (Stage 61: the seam's walk is asynchronous, the Walker's own.)
    Task ILegacyMovement.WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, CancellationToken cancellationToken) =>
        Walker.WalkToAsync(grid, target, arriveWithin, fight, cancellationToken: cancellationToken);
}
