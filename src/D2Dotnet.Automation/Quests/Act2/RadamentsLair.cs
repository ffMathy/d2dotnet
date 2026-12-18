
namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of the architecture's migration: Radament's Lair, of the ClearAreaQuest shape, with QuestRunner.Quests' arguments
// (Quests.cs).

/// <summary>Radament's Lair: Radament killed in the sewers' third level, then Atma (a skill point: his Book of Skill read).</summary>
public sealed class RadamentsLair(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act2RadamentsLair, AreaId.SewersLevel3Act2, minimumLevel: 1, MonsterId.Atma, MonsterId.Radament)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}
