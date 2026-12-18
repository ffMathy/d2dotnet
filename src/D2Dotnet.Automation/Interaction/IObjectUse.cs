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

/// <summary>An <see cref="IObjectUse"/> whose use of an object is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IObjectUse"/> shipped, so the routine is this interface's (the <see cref="ObjectInteractor"/> is one). What
/// uses an object as part of something bigger (a door on the way, a portal) nests it through <see cref="ObjectUses.Use"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IObjectUseSteps"/></example>
public interface IObjectUseSteps : IObjectUse
{
    /// <summary>
    /// <see cref="IObjectUse.UseObjectAsync"/> as a routine: a mark before the walk up to it, each side she comes at it from
    /// and each click; <paramref name="used"/> says at its end whether it did what <paramref name="until"/> waits for.
    /// </summary>
    /// <param name="objectClass">The object's kind.</param>
    /// <param name="used">Set at the end: true when it was used.</param>
    /// <param name="until">What the click should do; null: the click is enough.</param>
    /// <param name="only">That one object, when given.</param>
    Routine Use(ObjectId objectClass, StrongBox<bool> used, Func<bool>? until = null, UnitId? only = null);
}

/// <summary>Uses of objects as routines, of any <see cref="IObjectUse"/>.</summary>
public static class ObjectUses
{
    /// <summary>
    /// The use of an object as a routine: <paramref name="objects"/>' own when it is an <see cref="IObjectUseSteps"/>, else
    /// one step that runs <see cref="IObjectUse.UseObjectAsync"/> to its end.
    /// </summary>
    /// <param name="objects">Who uses it.</param>
    /// <param name="objectClass">The object's kind.</param>
    /// <param name="used">Set at the end: true when it was used.</param>
    /// <param name="until">What the click should do; null: the click is enough.</param>
    /// <param name="only">That one object, when given.</param>
    public static Routine Use(IObjectUse objects, ObjectId objectClass, StrongBox<bool> used, Func<bool>? until = null, UnitId? only = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(used);
        return objects is IObjectUseSteps steps
            ? steps.Use(objectClass, used, until, only)
            : Routines.Do("", async cancellationToken => used.Value = await objects.UseObjectAsync(objectClass, until, only, cancellationToken).ConfigureAwait(false));
    }
}
