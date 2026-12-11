using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Game;
using D2Dotnet.Maps;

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
    private DefaultMovement? _movement;

    /// <summary>The teleport path to a target, followed landing by landing.</summary>
    public TeleportPlanner TeleportPaths => _teleportPlanner ??= new TeleportPlanner(this, window, Clock,
        teleportOptions ?? new TeleportOptions(), new BotLogger<TeleportPlanner>());

    /// <summary>Teleport: the cast, each hop of a trip timed.</summary>
    public TeleportMobility Teleporting => _teleporting ??= new TeleportMobility(this, Caster, input, reader, Clock,
        castTiming ?? new CastTiming(), new BotLogger<TeleportMobility>());

    /// <summary>On foot: along a path, or straight at a spot.</summary>
    public WalkMobility Walking => _walking ??= new WalkMobility(this, input, () => Keys, reader, Clock, BotDiagnostics.Reporter,
        new BotLogger<WalkMobility>());

    /// <summary>Moves with the best usable mobility: a teleport, else a walk.</summary>
    public IMovement Movement => _movement ??= new DefaultMovement(this, [Teleporting, Walking]);

    /// <summary>
    /// Teleports to the point (a Sorceress with Teleport on a skill key and the mana for it): Teleport selected as the
    /// right skill, the cursor on the point, a right click. True once she has moved; false when she cannot cast it or
    /// did not move. Fleeing, the mana kept for the fight is spent on it too (see <see cref="CanCast"/>).
    /// </summary>
    public bool TeleportTo(Point point, bool quick = false, bool raw = false, bool fleeing = false) =>
        Teleporting.TeleportTo(point, quick, raw, fleeing);

    private bool TimedTeleport(Point to, ref double ms, bool raw = false) => Teleporting.TimedTeleport(to, ref ms, raw);

    // How far along the path a travelling teleport goes: 22 never moved her (beyond its reach on screen); the moat's 16 did.
    // (Stage 28: TeleportOptions.Hop.)
    private int TeleportHop => TeleportPaths.Options.Hop;

    /// <summary>
    /// The next landing on the teleport path to <paramref name="target"/> (worked out again when she is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    private Point? NextTeleport(MapGrid grid, Point target)
    {
        var next = TeleportPaths.NextTeleport(grid, target, _walkPath?.Count ?? 0, out var ahead);
        // What lies ahead is the teleport path now (monsters coming at her along it).
        if (ahead is not null)
            _walkPath = ahead;
        return next;
    }

    /// <summary>The teleport path she follows now (where she stands first, then each landing), for the overlay.</summary>
    public IReadOnlyList<Point> TeleportRoute => TeleportPaths.Route;

    /// <summary>When <see cref="TeleportRoute"/> was set.</summary>
    public DateTime TeleportRouteAt => TeleportPaths.RouteAt;

    // Teleporting along the way: a caster with Teleport and the mana for a cast, not fleeing, not in a town (where
    // no skill can be cast: thirteen casts on the way out of the Pandemonium Fortress, each then walked); travelling,
    // exploring and levelling alike. (Levelling teleported only with no monster within 20, and walked most of each
    // trip; what is within reach of a fight is fought before every hop all the same, and what a landing shows is
    // gone after next.)
    private bool TeleportTravel(MainPlayer me) =>
        // (As long as there is the mana for a cast: low mana is no reason to walk; it comes back on its own, no potion
        // drunk for teleporting.)
        !Retreating && !me.Area.IsTown() && CanCast(me, SkillId.Teleport);

    // ---- ILegacyMovement ----

    MainPlayer ILegacyMovement.Player() => Player();

    bool ILegacyMovement.CanCast(MainPlayer player, SkillId skill, bool fleeing) => CanCast(player, skill, fleeing);

    void ILegacyMovement.SkillKeyFailed(SkillId skill) => SkillKeyFailed(skill);

    (int X, int Y) ILegacyMovement.Aim(Point player, Point target, int aimHeight) => Aim(player, target, aimHeight);

    (int X, int Y) ILegacyMovement.ToScreen(Point player, Point target) => window.ToScreen(player, target);

    void ILegacyMovement.NoteFirstMove(AreaId area, string how) => NoteFirstMove(area, how);

    void ILegacyMovement.DrinkIfNeeded(MainPlayer player) => DrinkIfNeeded(player);

    MapGrid ILegacyMovement.GridHere() => GridHere();

    IEnumerable<Monster> ILegacyMovement.Enemies(Point from, int range) => Enemies(from, range);

    void ILegacyMovement.NoteHitWhileWalking() => _hitWhileWalking = true;

    string ILegacyMovement.StallFlags(Point from, Point to) => StallFlags(from, to);

    Func<MainPlayer, string> ILegacyMovement.WatchInput()
    {
        var callsAtStart = hook?.Calls();
        return player => StallInput(player, callsAtStart);
    }

    void ILegacyMovement.ClosePanels() => ClosePanels();

    void ILegacyMovement.WalkTo(MapGrid grid, Point target, int arriveWithin, bool fight) => WalkTo(grid, target, arriveWithin, fight);
}
