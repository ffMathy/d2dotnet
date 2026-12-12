using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 15) of docs/architecture.md: the HoradricCube's transmute, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>Items transmuted in the Horadric Cube.</summary>
public interface ITransmuter
{
    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true, CancellationToken cancellationToken = default);
}
