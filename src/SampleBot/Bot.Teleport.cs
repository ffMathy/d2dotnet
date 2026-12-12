using D2Dotnet;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;

// Stage 28 of docs/architecture.md: the movement is the library's. TeleportTo, TimedTeleport and the hop telemetry are
// its TeleportMobility, CanTeleportBy, NextTeleport and the teleport path's caches (_teleportPath, _noTeleportPath,
// _badLandings) its TeleportPlanner, FollowPath and MoveTo its WalkMobility (Bot.Walk.cs), all moved verbatim; DefaultMovement
// is the IMovement stage 29 swaps the copies of "teleport, else walk" for. The members here forward (deleted at stage 69);
// what the movement borrowed from the bot was the seam ILegacyMovement, retired at stage 69 (step 8).
internal sealed partial class Bot
{
    private TeleportMobility? _teleporting;
    private WalkMobility? _walking;
    private LeapMobility? _leaping;
    private BladeWarpMobility? _bladeWarping;
    private DefaultMovement? _movement;
    private IReadOnlyList<IMobility>? _mobilities;

    /// <summary>Her, read afresh at a safe point (stage 69, step 8: the library's, which <see cref="Player"/> forwards to).</summary>
    public HeartbeatPlayer PlayerRead => field ??= _services.GetRequiredService<HeartbeatPlayer>();

    /// <summary>The grid of the level she stands in (stage 69, step 8: the library's, registered by AddD2Automation).</summary>
    public IPlayerGrid PlayerGrid => field ??= _services.GetRequiredService<IPlayerGrid>();

    /// <summary>The teleport path to a target, followed landing by landing.</summary>
    // (Stage 69, step 8: registered by AddD2Automation, over the registered TeleportOptions, which the GoalHost also
    // passed the bot; resolved here.)
    public TeleportPlanner TeleportPaths => field ??= _services.GetRequiredService<TeleportPlanner>();

    /// <summary>Teleport: the cast, each hop of a trip timed.</summary>
    public TeleportMobility Teleporting => _teleporting ??= new TeleportMobility(PlayerRead, Mana, SkillKeys, ScreenAim, Heart.Arrival, Caster, input, reader, Clock,
        castTiming ?? new CastTiming(), new BotLogger<TeleportMobility>());

    /// <summary>On foot: along a path, or straight at a spot.</summary>
    public WalkMobility Walking => _walking ??= new WalkMobility(PlayerRead, ScreenAim, PlayerGrid, MonsterQueries,
        new Lazy<Walker>(() => Walker), new Lazy<IFieldUpkeep>(() => Upkeep), Heart.Arrival, Stalls, PanelCloser, input, () => Keys, reader, Clock, BotDiagnostics.Reporter,
        new BotLogger<WalkMobility>());

    /// <summary>
    /// Leap (stage 46 of docs/architecture.md): a Barbarian's jump, out of a danger and when a walk did not get her there;
    /// unused by a class without the skill.
    /// </summary>
    public LeapMobility Leaping => _leaping ??= new LeapMobility(PlayerRead, Mana, SkillKeys, ScreenAim, Heart.Arrival, PlayerGrid, Caster, input, Clock, new BotLogger<LeapMobility>());

    /// <summary>
    /// Blade Warp (stage 50 of docs/architecture.md): a Warlock's blink from 18, with a melee weapon in her hand; unused by
    /// a class without the skill.
    /// </summary>
    public BladeWarpMobility BladeWarping => _bladeWarping ??= new BladeWarpMobility(PlayerRead, Mana, SkillKeys, ScreenAim, Heart.Arrival, Caster, input, reader, Clock,
        castTiming ?? new CastTiming(), WeaponSkills.CanCast, new BotLogger<BladeWarpMobility>());

    /// <summary>The blinks the walk hops with, the first she can use: Teleport, then Blade Warp (stage 50).</summary>
    public IReadOnlyList<CastBlinkMobility> Blinks => [Teleporting, BladeWarping];

    /// <summary>Moves with the best usable mobility: a teleport, else a walk.</summary>
    public IMovement Movement => _movement ??= new DefaultMovement(PlayerRead, Mobilities);

    /// <summary>
    /// Her ways of moving (stage 41 of docs/architecture.md: the one list the movement, the hidden wall's handler and the
    /// keys bound read): Teleport and the walk; since stage 46 Leap too (a Barbarian's: none can use it without the skill,
    /// and a skill she does not have is skipped when the keys are bound); since stage 50 Blade Warp (a Warlock's, the same).
    /// </summary>
    public IReadOnlyList<IMobility> Mobilities => _mobilities ??= [Teleporting, BladeWarping, Leaping, Walking];

    // (Stage 69, step 8: TeleportToAsync and TimedTeleportAsync, forwarders to the TeleportMobility, went with the seam that
    // left them unused.)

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

    // (Stage 69, step 8: the ILegacyMovement seam is retired. Its player is the HeartbeatPlayer (PlayerRead), CanCast the
    // SkillMana, SkillKeyFailed the SkillKeyBinder, Aim and ToScreen the GameWindowAim, NoteFirstMove the AreaArrivalGuard,
    // DrinkIfNeeded the FieldUpkeep, GridHere and StallFlags the PlayerGrid, Enemies the MonsterQueries, NoteHitWhileWalking
    // and WalkTo the Walker, WatchInput the StallDiagnostics and ClosePanels the PanelCloser, each given to the roles.)
}
