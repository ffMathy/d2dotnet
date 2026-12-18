using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the default IMovement. Its two forms are the two shapes the copies of "teleport, else
// walk" took then: QuestsAct3's MoveTo (already within 3: nothing; a teleport there, else a walk along the paths) and the
// fight's escapes (Bot.Fight's "CanCast(Teleport, fleeing) && TeleportTo(quick, fleeing), else MoveTo"); Move takes the
// fight's other shapes (stage 29, which swapped the copies for it one per commit).
// Stage 61: the moves are asynchronous (MoveToAsync, EscapeAsync, MoveAsync), each mobility's move awaited; nothing else changed.

/// <summary>
/// Moves with the best usable mobility: the highest <see cref="IMobility.Score"/> among those that
/// <see cref="IMobility.CanUse"/>, the next tried when one does not move her; walking is always there last.
/// </summary>
public sealed class DefaultMovement : IMovement
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (.claude/rules/flow-and-interrupts.md). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IReadOnlyList<IMobility> _mobilities;

    /// <summary>Movement with <paramref name="mobilities"/> (a walk among them, or the moves can fail with nothing to fall back on).</summary>
    /// <param name="player">Her, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="mobilities">The ways to move.</param>
    public DefaultMovement(HeartbeatPlayer player, IEnumerable<IMobility> mobilities)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mobilities);
        _player = player;
        _mobilities = mobilities.ToList();
    }

    /// <summary>The ways to move.</summary>
    public IReadOnlyList<IMobility> Mobilities => _mobilities;

    /// <inheritdoc/>
    public bool Can(MobilityKind kind) => Can(kind, new MoveContext(_player.Player()));

    /// <inheritdoc/>
    public bool Can(MobilityKind kind, MoveContext context) => _mobilities.Any(m => m.Kind == kind && m.CanUse(context));

    /// <inheritdoc/>
    public bool Has(MobilityKind kind)
    {
        var player = _player.Player();
        return _mobilities.Any(m => m.Kind == kind && m.Has(player));
    }

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills => _mobilities.SelectMany(m => m.RequiredSkills).Distinct().ToList();

    /// <inheritdoc/>
    public async Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default)
    {
        if (_player.Player().Position.DistanceTo(to) <= 3)
            return true;
        return await MoveAsync(new MoveRequest(to), cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <inheritdoc/>
    public async Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) =>
        await MoveAsync(new MoveRequest(to) { Fleeing = true }, cancellationToken).ConfigureAwait(false) is not null;

    /// <inheritdoc/>
    public async Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var used = new StrongBox<MobilityKind?>();
        await Runner.RunAsync(Move(request, used), cancellationToken: cancellationToken).ConfigureAwait(false);
        return used.Value;
    }

    // (No panel of its own: the move is a step of what tells it.)

    /// <summary>
    /// <see cref="MoveAsync"/> as a routine: a mark (with no words of its own) before each way of moving tried;
    /// <paramref name="used"/> is set to the one that got her there, null when none did.
    /// </summary>
    /// <param name="request">Where to, and how.</param>
    /// <param name="used">Set to the way that got her there; null when none did.</param>
    public Routine Move(MoveRequest request, StrongBox<MobilityKind?> used)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(used);
        return Routines.Do("", cancellationToken => MoveCore(request, used, cancellationToken));
    }

    private async Task MoveCore(MoveRequest request, StrongBox<MobilityKind?> used,
        CancellationToken cancellationToken)
    {
        var first = new MoveContext(_player.Player(), request.Fleeing, request.Quick, request.Straight);
        var order = request.OnFootFirst
            ? _mobilities.OrderBy(m => m.Kind == MobilityKind.Walk ? 0 : 1).ThenByDescending(m => m.Score(first, request.TargetFor(m)))
            : _mobilities.OrderByDescending(m => m.Score(first, request.TargetFor(m)));
        var context = first;
        var tried = false;
        foreach (var mobility in order.ToList())
        {
            if (!request.Cast && mobility.Kind != MobilityKind.Walk)
                continue;
            if (request.Only is { } only && mobility.Kind != only)
                continue;
            // (Read again for each after the first: the failed move may have changed where she is, and whether the next
            // can be used is asked when it comes to it, as the copies asked CanCast only after the walk had failed.)
            if (tried)
                context = context with { Player = _player.Player() };
            if (!mobility.CanUse(context))
                continue;
            tried = true;
            await Runner.Scope.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
            request.Trying?.Invoke(mobility);
            if (await mobility.MoveToAsync(context, request.TargetFor(mobility), cancellationToken).ConfigureAwait(false))
            {
                used.Value = mobility.Kind;
                return;
            }
        }
    }

    /// <summary>The mobilities that can be used to <paramref name="to"/>, best first.</summary>
    public IReadOnlyList<IMobility> Usable(MoveContext context, Point to) =>
        _mobilities.Where(m => m.CanUse(context)).OrderByDescending(m => m.Score(context, to)).ToList();
}
