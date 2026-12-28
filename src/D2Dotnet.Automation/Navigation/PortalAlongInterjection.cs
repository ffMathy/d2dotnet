using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The character's town portal brought along on a walk through a level they were driven out of before: opened on arrival and again some steps on, while nothing is near, so
/// that the next flight is a few steps through it, healed, and back to the monsters that are left.
/// </summary>
public sealed class PortalAlongInterjection : IInterjection
{
    private readonly Func<AreaId, bool> _drivenOutOf;
    private readonly Func<CancellationToken, Task> _bring;
    private readonly HeartbeatPlayer _player;
    private readonly IWalkState _walk;

    /// <summary>Brings the portal along by <paramref name="bring"/> in the levels <paramref name="drivenOutOf"/> names.</summary>
    /// <param name="drivenOutOf">Whether the character was driven out of a level (<see cref="Town.PortalTracker.ComesAlong"/>: or their portal is brought along there anyway).</param>
    /// <param name="bring">Opens another portal once the last is some way behind and nothing is near (<see cref="Town.TownPortalService.BringPortalAlongAsync"/>).</param>
    /// <param name="player">The character.</param>
    /// <param name="walk">The retreat (none is opened while retreating).</param>
    public PortalAlongInterjection(Func<AreaId, bool> drivenOutOf, Func<CancellationToken, Task> bring, HeartbeatPlayer player, IWalkState walk)
    {
        ArgumentNullException.ThrowIfNull(drivenOutOf);
        ArgumentNullException.ThrowIfNull(bring);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(walk);
        (_drivenOutOf, _bring, _player, _walk) = (drivenOutOf, bring, player, walk);
    }

    /// <inheritdoc/>
    /// <remarks>Before the fight on the way (100): it is there for that fight.</remarks>
    public int Priority => 50;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context) => !_walk.Retreating && _drivenOutOf(_player.Player().Area);

    /// <inheritdoc/>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) => _bring(cancellationToken);
}
