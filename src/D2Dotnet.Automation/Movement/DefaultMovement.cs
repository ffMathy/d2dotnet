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
/// <see cref="IMobility.CanUse"/>, the next tried when one does not move them; walking is always there last.
/// </summary>
public sealed class DefaultMovement : IMovement
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IReadOnlyList<IMobility> _mobilities;

    /// <summary>Movement with <paramref name="mobilities"/> (a walk among them, or the moves can fail with nothing to fall back on).</summary>
    /// <param name="player">Them, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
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

    /// <summary>
    /// Told after every teleport away from monsters (<see cref="MoveRequest.Fleeing"/>), whichever part of the bot made it: what struck the
    /// character before it strikes there, not at the landing.
    /// </summary>
    public Action? Fled { get; init; }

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
    public async Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => MoveCoreAsync(request, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<MobilityKind?> MoveCoreAsync(MoveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await MoveCore(request, cancellationToken).ConfigureAwait(false);
    }

    // (No panel of its own: the move is a step of what tells it. A mark with no words of its own before each way of moving
    // tried; the one that got them there, null when none did.)
    private async Task<MobilityKind?> MoveCore(MoveRequest request, CancellationToken cancellationToken)
    {
        var first = new MoveContext(_player.Player(), request.Fleeing, request.Quick, request.Straight) { OnTheSpot = request.OnTheSpot };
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
            // (Read again for each after the first: the failed move may have changed where the character is, and whether the next
            // can be used is asked when it comes to it, as the copies asked CanCast only after the walk had failed.)
            if (tried)
                context = context with { Player = _player.Player() };
            // Nothing is cast at the ground they stand on, or a step beside it: there on foot when a walk went before, else that step is the
            // walk's. (Walked to within a step of a clear shot, which counted as not there, and teleported to it: 0 or 1 off in 4 of 18 failed
            // hops, each a cast's mana and a third of a second; run4004 14:13:12, run4006 14:27:58, run4008 15:00:09, 24 December 2026.)
            if (mobility.Kind != MobilityKind.Walk && context.Player.Position.DistanceTo(request.TargetFor(mobility)) < BesideIt)
            {
                if (tried)
                    return MobilityKind.Walk;
                continue;
            }

            if (!mobility.CanUse(context))
                continue;
            tried = true;
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
            request.Trying?.Invoke(mobility);
            if (await mobility.MoveToAsync(context, request.TargetFor(mobility), cancellationToken).ConfigureAwait(false))
            {
                if (request.Fleeing && mobility.Kind == MobilityKind.Blink)
                    Fled?.Invoke();
                return mobility.Kind;
            }
        }

        return null;
    }

    // Nearer than this a spot is stood on.
    private const int BesideIt = 2;

    /// <summary>The mobilities that can be used to <paramref name="to"/>, best first.</summary>
    public IReadOnlyList<IMobility> Usable(MoveContext context, Point to) =>
        _mobilities.Where(m => m.CanUse(context)).OrderByDescending(m => m.Score(context, to)).ToList();
}
