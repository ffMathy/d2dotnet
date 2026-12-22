namespace D2Dotnet.Automation.Steps.Panels;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>The quest log pictured.</summary>
/// <remarks>
/// Default <see cref="QuestLogProof"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IQuestLogProof"/></example>
public interface IQuestLogProof
{
    /// <summary>In town, opens the quest log, pictures it for the trail, and closes it; out of town the game alone is pictured.</summary>
    Task TakeAsync(string moment, CancellationToken cancellationToken = default);
}
