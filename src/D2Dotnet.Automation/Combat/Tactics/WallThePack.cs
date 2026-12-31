using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The build's ring of walls (<see cref="CharacterProfile.PackWall"/>) cast round the nearest of a named monster's pack as it runs up, so that
/// it has to break out before it strikes, while the character's shots go on. So are two or more of any that strike hard, whoever leads them.
/// </summary>
// (Baal's fifth wave: seven Minions of Destruction at Osmund's side within 3 s, stunned and knocked about, 99 % to 34 % of their life in 2 s,
// the golem and the mercenary dead; twenty points in Bone Prison and never one cast; run4118 22:51:04-22:51:18, 25 December 2026. "Putting
// a wall between you and an obnoxious boss": rankedboost.com/diablo-2/necromancer/builds/bone, read that day. skills.txt: no delay between
// two, and the bones stand 600 frames.)
public sealed class WallThePack : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    private readonly List<(Point At, DateTimeOffset When)> _rings = [];
    private DateTimeOffset _last;

    /// <summary>From how near to how far a monster is walled in: nearer by the time the ring stands, it would hold the character too.</summary>
    public const int Nearest = 5, Farthest = 15;

    /// <summary>How many of them make a pack to wall in.</summary>
    public const int Pack = 3;

    // How many of those that strike hard are enough, whoever leads them.
    private const int HardOnes = 2;

    /// <summary>The least time between two rings: the attacks go on between them.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    // How far from where a ring was cast a monster still stands in it.
    private const int Ring = 3;

    // How long the bones stand unbroken (skills.txt, Bone Prison's Param2: 600 frames). A cap: one that broke out is seen by where it is.
    private static readonly TimeSpan Stands = TimeSpan.FromSeconds(24);

    /// <summary>Walls in through <paramref name="cast"/>.</summary>
    /// <param name="monsters">The enemies near the character.</param>
    /// <param name="mana">Whether the mana is there.</param>
    /// <param name="cast">The cast.</param>
    /// <param name="profiles">Which skill.</param>
    /// <param name="clock">The time of the last casts.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public WallThePack(MonsterQueries monsters, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_monsters, _mana, _cast, _profiles, _time, _steps) = (monsters, mana, cast, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Which monsters shoot: a wall does not keep their shots off, so those that stand off to shoot are left out (null: none known to).</summary>
    public Shooters? Shooters { get; init; }

    /// <inheritdoc/>
    // (After the stun, 555, for those at arm's length; before the golem, 580, which holds what gets through.)
    public int Order => 575;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var now = _time.GetUtcNow();
        if (_profiles.For(player).PackWall is not { } wall || now - _last < Every)
            return TacticResult.Pass;
        _rings.RemoveAll(r => now - r.When > Stands);
        var pack = _monsters.Enemies(player.Position, Farthest).Where(m => Named(m) || Hard(m)).ToList();
        // (By the time the ring stands, not as the cast begins: round a Fallen 6 off, 2 off a second later, it closed round the character too, who walked against their own bones for 8 s
        // and left a rune and a potion lying outside them; run4562 02:17:17-02:17:42, 31 December 2026.)
        var cast = player.CastingFrames / 25.0;
        // (Ordinary ones that strike hard are the pack to keep off as well: Venom Lords took more of Osmund's life than any other kind in Hell's Act IV, 3,500 in 54 minutes, and none was
        // walled in once, no named one leading them; run4584-4585, 31 December 2026.)
        bool Hard(Monster m) => _monsters.StrikesHard(player, m);
        // (And one in the midst of a blow or a breath stands till it is over: a Venom Lord crosses 11 in the time of a cast, but breathes its fire from 5 to 8 off.)
        // (One that breathes fire and comes up to swing all the same, as a Venom Lord does, is held off its blows; only those that stand off and shoot are left out.)
        if (pack.Count < Pack && pack.Count(Hard) < HardOnes
            || pack.Where(m => m.Position.DistanceTo(player.Position) - (MonsterQueries.MidBlow(m) ? 0 : _monsters.Comes(m, cast)) >= Nearest && !_rings.Any(r => r.At.DistanceTo(m.Position) <= Ring)
                    && !(Shooters?.Shoots(m, player.Area) == true && _monsters.StandsOff(m)) && context.Grid.IsLineClear(player.Position, m.Position))
                .MinBy(m => m.Position.DistanceTo(player.Position)) is not { } next
            || !_mana.CanCast(player, wall) || !_cast.CanSelect(player, wall))
            return TacticResult.Pass;
        var name = SkillWords.Of(wall);
        await _steps.MarkAsync($"walling in the {next.Class} with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, next, wall, "WallThePack", cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        _last = _time.GetUtcNow();
        _rings.Add((next.Position, _last));
        CombatLog.Line(_logger, $"{name} round {next.Class} {next.Id.Value}, {next.Position.DistanceTo(player.Position):0} off: {pack.Count} of its pack within {Farthest} (life {player.LifePercent}%).");
        return TacticResult.Handled;
    }

    // One of a named monster's pack, or a champion's. (Not an act boss, who strikes past any wall: the golem's.)
    private static bool Named(Monster m) => m.Type is not MonsterType.Normal && !DefaultSurvivalPolicy.ActBosses.Contains(m.Class);
}
