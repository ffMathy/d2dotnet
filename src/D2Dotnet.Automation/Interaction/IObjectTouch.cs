using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

/// <summary>
/// An object touched once: beside <see cref="IObjectUse"/>, which clicks again and from other sides until the click takes.
/// For an object that answers only when its turn has come (the Cairn Stones light one by one in the order on the Scroll of
/// Inifuss; one touched out of turn does nothing at all, and no number of clicks changes that).
/// </summary>
/// <remarks>
/// Default <see cref="ObjectInteractor"/>. An <see cref="IObjectUse"/> of your own that implements it too is asked; one
/// that does not is asked to use the object as usual.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IObjectTouch"/></example>
public interface IObjectTouch
{
    /// <summary>
    /// Walks up to the nearest object of <paramref name="objectClass"/>, clicks it a single time and waits for
    /// <paramref name="until"/>; false when the click did nothing.
    /// </summary>
    /// <param name="objectClass">The object's kind.</param>
    /// <param name="until">What the click should do, waited for.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> TouchObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default);
}
