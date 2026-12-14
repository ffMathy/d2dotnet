using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>The Horadric Cube given these very items, not any of their kind: a craft takes one ring of several.</summary>
/// <remarks>
/// Default <see cref="HoradricCube"/>, the recipe clicked together in the open cube. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IItemTransmuter"/></example>
public interface IItemTransmuter
{
    /// <summary>Transmutes the carried <paramref name="inputs"/> into the item <paramref name="isOutput"/> tells, which ends in the inventory.</summary>
    /// <param name="inputs">The items, carried.</param>
    /// <param name="output">What comes out, for the log: "a Caster Amulet".</param>
    /// <param name="isOutput">Tells what comes out from what went in.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    /// <returns>The item made.</returns>
    /// <exception cref="World.NavigationStuckException">The cube did not open, an input was missing or not picked up, or nothing came out.</exception>
    Task<Item> TransmuteItemsAsync(IReadOnlyList<Item> inputs, string output, Func<Item, bool> isOutput, CancellationToken cancellationToken = default);
}
