using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Her mercenary below half his life in the middle of a pack: she teleports clear of them all, which takes him along (the
/// game puts him beside her where she lands), and the fight starts anew from there.
/// </summary>
// (The Chaos Sanctuary, 2026-12-14, 12:24:46: one monster near her, eleven Doom Knights round him; he fell from 45% to nothing
// in 4 s while she shot from afar and walked to a shrine. Every such death is 30,720 gold at her level. Maxroll's mercenary guide: her
// Teleport takes him to where she lands; by players' reports a very short one does not call off one already fighting, so the
// hop goes the farthest there is, and the line says where he was after it.)
public sealed class MercenaryRescue : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    /// <summary>The life (percent) he is taken out below, how many round him are a pack, and how near they count.</summary>
    public const int Below = 50, Pack = 4, Round = 8;

    // Beside her after the hop, and the time between two hops; longer after one that left him where he was.
    private const int Beside = 10;
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(4), AfterLeft = TimeSpan.FromSeconds(20);

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TeleportPlanner? _casts;
    private readonly WalkedGround? _walked;
    private DateTime _notBefore = DateTime.MinValue;

    /// <summary>Takes him along through <paramref name="movement"/>.</summary>
    /// <param name="reader">The mercenary.</param>
    /// <param name="monsters">The enemies round him and her.</param>
    /// <param name="movement">The hop.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between two hops.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known.</param>
    /// <param name="walked">Where she has been, if noted: a landing there before any other.</param>
    public MercenaryRescue(GameReader reader, MonsterQueries monsters, IMovement movement, IActivityReporter reporter, IGameClock clock, ILogger? logger = null,
        TeleportPlanner? casts = null, WalkedGround? walked = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _monsters, _movement, _reporter, _time, _casts, _walked) = (reader, monsters, movement, reporter, clock.Time, casts, walked);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 560;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => cancellationToken => TryCore(context, result, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TryCore(FightContext context, StrongBox<TacticResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, now) = (context.Player, _time.GetUtcNow().UtcDateTime);
        if (now < _notBefore || player.Area.IsTown() || Mercenary() is not { LifePercent: > 0 and < Below } mercenary
            || _monsters.Enemies(mercenary.Position, Round).Count() is var pack && pack < Pack
            || !_movement.Can(MobilityKind.Blink, new MoveContext(player)))
            { result.Value = TacticResult.Pass; yield break; }
        var enemies = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).Concat(_monsters.Enemies(mercenary.Position, 20)).Select(m => m.Position).Distinct().ToList();
        if (OutOfThePack.Landing(context.Grid, player.Position, enemies, _casts is null ? null : p => _casts.Reaches(player.Position, p),
                _walked is null ? null : p => _walked.Since(player.Area, p)) is not { } to)
            { result.Value = TacticResult.Pass; yield break; }
        _notBefore = now + Between;
        yield return new RoutineMark($"teleporting her mercenary out of {pack} monsters round him");
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            { result.Value = TacticResult.Pass; yield break; }
        var off = Mercenary() is { } after ? after.Position.DistanceTo(to) : (double?)null;
        if (off is not <= Beside)
            _notBefore = now + AfterLeft;
        CombatLog.Line(_logger, $"Teleported out for the mercenary (his life {mercenary.LifePercent}%, {pack} monsters round him): "
                                + (off is { } steps ? steps <= Beside ? "he came along." : $"he is {steps:0} steps from her still." : "he is out of sight."));
        { result.Value = TacticResult.End("the mercenary out of the pack"); yield break; }
    }

    private Monster? Mercenary() => _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
}
