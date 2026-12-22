using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 69 (step 15) of the architecture's migration: where a level places an object or a monster (the ActMapCache's: the ObjectInteractor's PresetPosition
// and the bot's PresetMonster asked the act's map for them). A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>Where the act's levels place objects and monsters.</summary>
/// <remarks>
/// Default <see cref="ActMapCache"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="ILevelPresets"/></example>
public interface ILevelPresets
{
    /// <summary>Where <paramref name="area"/> places an object of <paramref name="objectClass"/>, or null.</summary>
    Point? PresetPosition(AreaId area, ObjectId objectClass);

    /// <summary>Where <paramref name="area"/> places <paramref name="monster"/>, or null.</summary>
    Point? PresetMonster(AreaId area, MonsterId monster);

    // (Stage 69, step 16: the ActMapCache's NpcPresets, LevelPlaces and PresetPositions, which the act quests took from the
    // SampleBot's bot through ILegacyActQuests over the same act map.)

    /// <summary>The NPCs <paramref name="area"/> places (monstats.txt's row, or its row count plus a super unique's, and where, in the world).</summary>
    IReadOnlyList<(int ClassId, Point Position)> NpcPresets(AreaId area);

    /// <summary>True when <paramref name="area"/>, a level of the act the character is in, places an object of <paramref name="objectClass"/>.</summary>
    bool LevelPlaces(AreaId area, ObjectId objectClass);

    /// <summary>Every place <paramref name="area"/> (a level of the act the character is in) puts an object of <paramref name="objectClass"/>, in the world.</summary>
    IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass);
}
