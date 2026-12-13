namespace D2Dotnet.Automation.Steps.Panels;

// Stage 69 (step 16) of docs/architecture.md: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>The quest log pictured.</summary>
public interface IQuestLogProof
{
    /// <summary>Opens the quest log, pictures it for the trail, and closes it.</summary>
    void Take(string moment);
}
