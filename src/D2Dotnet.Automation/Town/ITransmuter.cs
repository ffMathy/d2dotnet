using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 15) of the architecture's migration: the HoradricCube's transmute, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>Items transmuted in the Horadric Cube.</summary>
/// <remarks>
/// Default <see cref="HoradricCube"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITransmuter"/></example>
public interface ITransmuter
{
    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true, CancellationToken cancellationToken = default);
}
