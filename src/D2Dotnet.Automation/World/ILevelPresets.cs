using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 69 (step 15) of docs/architecture.md: where a level places an object or a monster (the ActMapCache's: the ObjectInteractor's PresetPosition
// and the bot's PresetMonster asked the act's map for them). A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>Where the act's levels place objects and monsters.</summary>
public interface ILevelPresets
{
    /// <summary>Where <paramref name="area"/> places an object of <paramref name="objectClass"/>, or null.</summary>
    Point? PresetPosition(AreaId area, ObjectId objectClass);

    /// <summary>Where <paramref name="area"/> places <paramref name="monster"/>, or null.</summary>
    Point? PresetMonster(AreaId area, MonsterId monster);
}
