using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Fighting ----

    // Stage 34 of docs/architecture.md: FightNearby is the library's Combat.AreaClearer (with its SummonersFirstSelector),
    // CastRange and MissileHalfWidth its RangedPositioning's, the monsters given up on its World.TargetBlacklist
    // (Bot.Combat.cs), moved verbatim; these forward to them.

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first, from a little further;
    /// then those a missile can reach in a straight line, then the others the player can walk to within twice the range.
    /// </summary>
    // (Stage 62: the clear is asynchronous; stage 64: the bot's callers await it.)
    public Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default) => Clearer.FightNearbyAsync(range, worth, cancellationToken: cancellationToken);

    // How far a bolt is cast from, in subtiles.
    private const int CastRange = RangedPositioning.CastRange;

    // Half a missile's width, in subtiles.
    private const float MissileHalfWidth = RangedPositioning.MissileHalfWidth;

    private bool GivenUp(UnitId id) => Blacklist.GivenUp(id);

    private bool Hopeless(MainPlayer player, Monster monster) => Blacklist.Hopeless(player, monster);

    // ---- Fire on the ground ----

    // Stage 34: the fire, the lightning and the rays are the library's Combat.HazardService, the clear shot its
    // RangedPositioning (Bot.Combat.cs), moved verbatim; these forward to them.

    /// <summary>Where enemy fire lies on the ground within 20 of her; a sorceress's own is left out.</summary>
    public IReadOnlyList<Point> GroundFire() => Hazards.GroundFire();

    // How far a spot is from the ray that starts at a and goes through b (a beam cast from a at b).
    private static double FromRay(Point a, Point b, Point p) => HazardService.FromRay(a, b, p);

    // True when a spot is within 3 of fire on the ground.
    private static bool InFire(Point p, IReadOnlyList<Point> fire) => HazardService.InFire(p, fire);

    /// <summary>Out of fire on the ground when she stands within 2 of it. True when she moved.</summary>
    public Task<bool> StepOutOfFireAsync(MainPlayer player, CancellationToken cancellationToken = default) => Hazards.StepOutOfFireAsync(player, cancellationToken: cancellationToken);

    /// <summary>Enemy lightning within 6 of her: out of its way at once, at most once every 0.6 s. True when she moved.</summary>
    public Task<bool> DodgeLightningAsync(MainPlayer player, Monster? from = null, CancellationToken cancellationToken = default) => Hazards.DodgeLightningAsync(player, from, cancellationToken: cancellationToken);

    /// <summary>The way to the nearest place from which the target can be shot, at most 15 steps; null when there is none.</summary>
    public IReadOnlyList<Point>? WayToClearShot(MapGrid grid, Monster target, IReadOnlyList<Monster> enemies, int castRange = CastRange - 1) =>
        Positioning.WayToClearShot(grid, target, enemies, castRange);

    /// <summary>Attacks one monster with the class's combat until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    // (Stage 35 of docs/architecture.md: the loop is the library's Combat.FightEngine, its rules the tactics in the old
    // order (Bot.Combat.cs); stage 36 split the rest of the loop, the LegacyFightTail that was here, into PressingAttacker,
    // DoorOnLine, LineOfSight, Approach, Kite, ArmsLengthAttacker, ClearLine, NoDamageReposition, CasterMeleeGiveUp and
    // AttackTarget.)
    // (Stage 62: the engine's fight is asynchronous; stage 64: the bot's callers await it.)
    public Task FightAsync(UnitId id, int seconds = 12, CancellationToken cancellationToken = default) => Fights.FightAsync(id, seconds, cancellationToken: cancellationToken);

    /// <summary>
    /// What is round a spot (stage 69, step 3: the library's SceneDescriber, moved verbatim; hand-built, it reads the
    /// bot's monster queries).
    /// </summary>
    public D2Dotnet.Automation.Diagnostics.SceneDescriber Scenes => field ??= new D2Dotnet.Automation.Diagnostics.SceneDescriber(reader, MonsterQueries);

    // The monsters (kind, rank, mods, mode, distance) and missiles within 12 of a spot, for finding out what hurt her.
    // (Stage 69, step 3: the SceneDescriber's; a forwarder while the survival's and the death's seams call it.)
    private string Surroundings(Point at) => Scenes.Surroundings(at);

    // (Stage 35: the target's animation modes seen during a fight are the FightSession's ModesSeen.)

    /// <summary>
    /// Whether she has the mana for a skill, and what it costs (stage 69 of docs/architecture.md: the library's SkillMana,
    /// moved verbatim; hand-built, it reads the bot's mobilities and the game's profile).
    /// </summary>
    public D2Dotnet.Automation.Combat.SkillMana Mana => field ??= new D2Dotnet.Automation.Combat.SkillMana(data, () => Mobilities, Game.ProfileOf);

    /// <summary>The skill's mana cost at her level of it (0 when unknown).</summary>
    public double ManaCostOf(MainPlayer player, SkillId skill) => Mana.ManaCostOf(player, skill);

    /// <summary>
    /// True when the player has the skill and the mana for it at its current level; Teleport also leaves the mana of her
    /// profile's reserve unless <paramref name="fleeing"/> (see <see cref="D2Dotnet.Automation.Combat.SkillMana.CanCast"/>).
    /// </summary>
    public bool CanCast(MainPlayer player, SkillId skill, bool fleeing = false) => Mana.CanCast(player, skill, fleeing);

    // A monster she would fight now in range with a clear line (what ends a walk step early); or one coming at her
    // along the way ahead, from further. (Stage 34: the library's World.ThreatTracker.)
    private bool MonsterToFight() => Threats.MonsterToFight();
}
