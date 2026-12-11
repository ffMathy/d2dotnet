using D2Dotnet.Automation.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 27 of docs/architecture.md (section 8.3): the SampleBot's Bot._portalArea and ForgetPortal, and the lifecycle
// handler ForgetPortalOnNewGame of stage 26's behaviour commit (order 0: forgotten before leaving and after entering, on
// every new-game path), in one place. Game-scoped: a portal never outlives its game.

/// <summary>
/// The area of the town portal she came home by, left standing in town as a way back there; forgotten with every new
/// game (a portal belongs to the game it was cast in).
/// </summary>
public sealed class PortalTracker : IGameLifecycleHandler
{
    /// <summary>The area the last town portal was opened in, or null when none stands to go back through.</summary>
    public AreaId? Area { get; private set; }

    /// <summary>Remembers the portal she just came home by, from <paramref name="area"/>.</summary>
    public void Remember(AreaId area) => Area = area;

    /// <summary>Forgets the way back through the town portal (taken, or it leads somewhere too dangerous).</summary>
    public void Forget() => Area = null;

    /// <inheritdoc />
    /// <remarks>First of all (0): before the skill keys (100) and the corpse (200).</remarks>
    public int Order => 0;

    /// <inheritdoc />
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        Forget();
        return default;
    }

    /// <inheritdoc />
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        Forget();
        return default;
    }
}
