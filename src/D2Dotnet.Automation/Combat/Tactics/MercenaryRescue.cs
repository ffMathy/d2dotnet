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
/// Their mercenary below half their life in the middle of a pack: the character teleports clear of them all, which takes them along (the
/// game puts them beside them where the character lands), and the fight starts anew from there.
/// </summary>
// (The Chaos Sanctuary, 2026-12-14, 12:24:46: one monster near them, eleven Doom Knights round them; they fell from 45% to nothing
// in 4 s while the character shot from afar and walked to a shrine. Every such death is 30,720 gold at their level. Maxroll's mercenary guide: them
// Teleport takes them to where the character lands; by players' reports a very short one does not call off one already fighting, so the
// hop goes the farthest there is, and the line says where they were after it.)
public sealed class MercenaryRescue : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>The life (percent) they are taken out below, how many round them are a pack, and how near they count.</summary>
    public const int Below = 50, Pack = 4, Round = 8;

    // Beside them after the hop, and the time between two hops; longer after one that left them where they were.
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

    /// <summary>Takes them along through <paramref name="movement"/>.</summary>
    /// <param name="reader">The mercenary.</param>
    /// <param name="monsters">The enemies round them and them.</param>
    /// <param name="movement">The hop.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between two hops.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known.</param>
    /// <param name="walked">Where the character has been, if noted: a landing there before any other.</param>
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
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, now) = (context.Player, _time.GetUtcNow().UtcDateTime);
        if (now < _notBefore || player.Area.IsTown() || Mercenary() is not { LifePercent: > 0 and < Below } mercenary
            || _monsters.Enemies(mercenary.Position, Round).Count() is var pack && pack < Pack
            || !_movement.Can(MobilityKind.Blink, new MoveContext(player)))
            return TacticResult.Pass;
        var enemies = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).Concat(_monsters.Enemies(mercenary.Position, 20)).DistinctBy(m => m.Id).ToList();
        if (OutOfThePack.LandingAhead(context.Grid, player, enemies, _monsters, _casts is null ? null : p => _casts.Reaches(player.Position, p),
                _walked is null ? null : p => _walked.Since(player.Area, p)) is not { } to)
            return TacticResult.Pass;
        _notBefore = now + Between;
        await Steps.MarkAsync($"teleporting their mercenary out of {pack} monsters round them", cancellationToken).ConfigureAwait(false);
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return TacticResult.Pass;
        var off = Mercenary() is { } after ? after.Position.DistanceTo(to) : (double?)null;
        if (off is not <= Beside)
            _notBefore = now + AfterLeft;
        CombatLog.Line(_logger, $"Teleported out for the mercenary (their life {mercenary.LifePercent}%, {pack} monsters round them): "
                                + (off is { } steps ? steps <= Beside ? "they came along." : $"they are {steps:0} steps from them still." : "they are out of sight."));
        return TacticResult.End("the mercenary out of the pack");
    }

    private Monster? Mercenary() => _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
}
