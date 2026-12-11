using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of docs/architecture.md: the default IMovement. Its two forms are the two shapes the copies of "teleport, else
// walk" take today: QuestsAct3's MoveTo (already within 3: nothing; a teleport there, else a walk along the paths) and the
// fight's escapes (Bot.Fight's "CanCast(Teleport, fleeing) && TeleportTo(quick, fleeing), else MoveTo"). Stage 29 swaps the
// copies for it, one per commit.

/// <summary>
/// Moves with the best usable mobility: the highest <see cref="IMobility.Score"/> among those that
/// <see cref="IMobility.CanUse"/>, the next tried when one does not move her; walking is always there last.
/// </summary>
public sealed class DefaultMovement : IMovement
{
    private readonly ILegacyMovement _legacy;
    private readonly IReadOnlyList<IMobility> _mobilities;

    /// <summary>Movement with <paramref name="mobilities"/> (a walk among them, or the moves can fail with nothing to fall back on).</summary>
    /// <param name="legacy">The player's read.</param>
    /// <param name="mobilities">The ways to move.</param>
    public DefaultMovement(ILegacyMovement legacy, IEnumerable<IMobility> mobilities)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(mobilities);
        _legacy = legacy;
        _mobilities = mobilities.ToList();
    }

    /// <summary>The ways to move.</summary>
    public IReadOnlyList<IMobility> Mobilities => _mobilities;

    /// <inheritdoc/>
    public bool Can(MobilityKind kind)
    {
        var context = new MoveContext(_legacy.Player());
        return _mobilities.Any(m => m.Kind == kind && m.CanUse(context));
    }

    /// <inheritdoc/>
    public bool MoveTo(Point to)
    {
        var context = new MoveContext(_legacy.Player());
        if (context.Player.Position.DistanceTo(to) <= 3)
            return true;
        return Move(context, to);
    }

    /// <inheritdoc/>
    public bool Escape(Point to) => Move(new MoveContext(_legacy.Player(), Fleeing: true), to);

    /// <summary>The mobilities that can be used to <paramref name="to"/>, best first.</summary>
    public IReadOnlyList<IMobility> Usable(MoveContext context, Point to) =>
        _mobilities.Where(m => m.CanUse(context)).OrderByDescending(m => m.Score(context, to)).ToList();

    private bool Move(MoveContext context, Point to)
    {
        foreach (var mobility in Usable(context, to))
        {
            if (mobility.MoveTo(context, to))
                return true;
            // (Read again for the next: the failed move may have changed where she is.)
            context = context with { Player = _legacy.Player() };
        }

        return false;
    }
}
