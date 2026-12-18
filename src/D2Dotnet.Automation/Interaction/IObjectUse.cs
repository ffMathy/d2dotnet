using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 12) of the architecture's migration: the object click the doors, the levers and trap doors over warps, the
// waypoints, the Arcane Sanctuary's portal and the red portals asked of the SampleBot's bot through
// ILegacyNavigation.UseObjectAsync (the ObjectInteractor's). A role, so they take it late (Lazy: the walk opens doors with
// it, and it walks) and their tests note the click rather than walk up to the object.

/// <summary>Uses an object: walked up to, clicked, and what the click should do waited for.</summary>
/// <remarks>
/// Default <see cref="ObjectInteractor"/>: the object is targeted through the game's memory. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IObjectUse"/></example>
public interface IObjectUse
{
    /// <summary>
    /// Uses the nearest object of <paramref name="objectClass"/> (<paramref name="only"/> that one, when given): walks up
    /// to it and clicks it, then waits for <paramref name="until"/>. False when it could not.
    /// </summary>
    /// <param name="objectClass">The object's kind.</param>
    /// <param name="until">What the click should do, waited for; none when null.</param>
    /// <param name="only">That one object, when given.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Strikes the nearest object of <paramref name="objectClass"/> with the weapon in hand, blow after blow from the same
    /// spot, until <paramref name="done"/> holds: one that takes more than one (the Compelling Orb two, the Hellforge
    /// three). False when it never did.
    /// </summary>
    /// <param name="objectClass">The object's kind.</param>
    /// <param name="done">What the last blow does.</param>
    /// <param name="maxStrikes">The most clicks given.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    async Task<bool> StrikeObjectAsync(ObjectId objectClass, Func<bool> done, int maxStrikes = 8, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        for (var strike = 0; strike < maxStrikes && !done(); strike++)
            await UseObjectAsync(objectClass, cancellationToken: cancellationToken).ConfigureAwait(false);
        return done();
    }
}
