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
/// it has to break out before it strikes, while the character's shots go on. So are two or more of any that strike hard, whoever leads them, and one that outruns the character.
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
    private readonly List<(UnitId Round, Point At, bool Stands, DateTimeOffset When)> _rings = [];
    private DateTimeOffset _last;

    /// <summary>From how near to how far a monster is walled in: nearer by the time the ring stands, it would hold the character too.</summary>
    public const int Nearest = 5, Farthest = 15;

    // How far off one that runs up may be as the cast begins: what the character's shots reach.
    private const int Seen = 22;

    /// <summary>How many of them make a pack to wall in.</summary>
    public const int Pack = 3;

    // How many of those that strike hard are enough, whoever leads them.
    private const int HardOnes = 2;

    // At this much life or less a lone one is shot rather than walled in.
    private const int NearlyDead = 40;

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
    // (Between two rings of its own turn an attack: what the pack dies of is the attacks. In 110 runs the 25 fights left with nobody killed had 2.4 rings in ten seconds, those won 0.7.)
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _ringedIn is { } at && ReferenceEquals(at.Fight, context.Session) && context.Session.Attacks <= at.Attacks && _time.GetUtcNow() - _last < AgainAfter
            ? ValueTask.FromResult(TacticResult.Pass) : WallAsync(context, 1, cancellationToken);
    }

    // The fight of the last ring, and the attacks made in it by then.
    private (FightSession Fight, int Attacks)? _ringedIn;

    // How long the attack owed between two rings is waited for: with none to be made (a target out of reach) the next goes up all the same.
    private static readonly TimeSpan AgainAfter = TimeSpan.FromSeconds(3);

    /// <summary>A ring while a whole pack (<see cref="Pack"/>) runs loose, for what else comes before the walls; <see cref="TacticResult.Pass"/> once fewer do.</summary>
    internal ValueTask<TacticResult> WhilePackIsLooseAsync(FightContext context, CancellationToken cancellationToken) => WallAsync(context, Pack, cancellationToken);

    private async ValueTask<TacticResult> WallAsync(FightContext context, int least, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var now = _time.GetUtcNow();
        if (_profiles.For(player).PackWall is not { } wall || now - _last < Every)
            return TacticResult.Pass;
        _rings.RemoveAll(r => now - r.When > Stands);
        // (By the time the ring stands, not as the cast begins: round a Fallen 6 off, 2 off a second later, it closed round the character too, who walked against their own bones for 8 s
        // and left a rune and a potion lying outside them; run4562 02:17:17-02:17:42, 31 December 2026.)
        var cast = player.CastingFrames / 25.0;
        double Off(Monster m) => m.Position.DistanceTo(player.Position);
        // (Where it was caught is seen once the bones stand: reckoned from its pace, one already held got a second ring 3 s after the first, a Doom Knight 17 off both times;
        // run4597 14:48:44-14:48:47, 31 December 2026.)
        for (var i = 0; i < _rings.Count; i++)
        {
            if (!_rings[i].Stands && (now - _rings[i].When).TotalSeconds >= cast)
                _rings[i] = _rings[i] with { Stands = true, At = _monsters.Enemies(player.Position, Seen + Farthest).FirstOrDefault(m => m.Id == _rings[i].Round)?.Position ?? _rings[i].At };
        }

        // (One that runs up is walled in where it will be: the Infector of Souls' twelve, extra fast, were 17 to 24 off as they set out and at Osmund's side a second later, with no ring cast;
        // run4596 14:26:04-14:26:12, 31 December 2026.)
        double Runs(Monster m) => MonsterQueries.OnTheMove(m) ? Math.Min(_monsters.Comes(m, cast), Off(m)) : 0;
        var pack = _monsters.Enemies(player.Position, Seen).Where(m => Off(m) - Runs(m) <= Farthest && (Named(m) || Hard(m))).ToList();
        // (Ordinary ones that strike hard are the pack to keep off as well: Venom Lords took more of Osmund's life than any other kind in Hell's Act IV, 3,500 in 54 minutes, and none was
        // walled in once, no named one leading them; run4584-4585, 31 December 2026.)
        bool Hard(Monster m) => _monsters.StrikesHard(player, m);
        // (And one in the midst of a blow or a breath stands till it is over: a Venom Lord crosses 11 in the time of a cast, but breathes its fire from 5 to 8 off.)
        // (One that breathes fire and comes up to swing all the same, as a Venom Lord does, is held off its blows; only those that stand off and shoot are left out.)
        // (One alone, when the character cannot get away from it: a Pit Lord took 1,174 of Osmund's 1,022 life in 5.8 s, up to 345 at once, where a ring costs one cast and killing it
        // six to eight; driven out of the River of Flame five times in three minutes; run4596 14:35:35-14:39:03, 31 December 2026.)
        bool Runner(Monster m) => MonsterQueries.OnTheMove(m) && m.LifePercent > NearlyDead && Hard(m) && _monsters.KeepsUp(m, player);
        if (pack.Count < Pack && pack.Count(Hard) < HardOnes && !pack.Any(Runner))
            return TacticResult.Pass;
        // (Nor one that flies: a Wraith was walled in six times in 26 s and flew on out of each ring; run4596 14:27:41-14:28:07, 31 December 2026.)
        var loose = pack.Where(m => !_monsters.Flies(m) && !_rings.Any(r => r.At.DistanceTo(m.Position) <= Ring) && !(Shooters?.Shoots(m, player.Area) == true && _monsters.StandsOff(m))).ToList();
        if (loose.Count < least
            || loose.Where(m => Off(m) - (MonsterQueries.MidBlow(m) ? 0 : _monsters.Comes(m, cast)) >= Nearest && context.Grid.IsLineClear(player.Position, m.Position))
                .MinBy(Off) is not { } next
            || !_mana.CanCast(player, wall) || !_cast.CanSelect(player, wall))
            return TacticResult.Pass;
        var name = SkillWords.Of(wall);
        await _steps.MarkAsync($"walling in the {next.Class} with {name}", cancellationToken).ConfigureAwait(false);
        if (!await _cast.AtUnitAsync(player, next, wall, "WallThePack", cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        (_last, _ringedIn) = (_time.GetUtcNow(), (context.Session, context.Session.Attacks));
        _rings.Add((next.Id, next.Position, false, _last));
        CombatLog.Line(_logger, $"{name} round {next.Class} {next.Id.Value}, {next.Position.DistanceTo(player.Position):0} off: {pack.Count} of its pack within {Farthest} (life {player.LifePercent}%).");
        return TacticResult.Handled;
    }

    // One of a named monster's pack, or a champion's. (Not an act boss, who strikes past any wall: the golem's.)
    private static bool Named(Monster m) => m.Type is not MonsterType.Normal && !DefaultSurvivalPolicy.ActBosses.Contains(m.Class);
}
