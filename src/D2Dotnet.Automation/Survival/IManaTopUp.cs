namespace D2Dotnet.Automation.Survival;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>Their mana topped up before something that needs a lot of it.</summary>
/// <remarks>
/// Default <see cref="FieldUpkeep"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="IManaTopUp"/></example>
public interface IManaTopUp
{
    /// <summary>Mana up to <paramref name="percent"/>: potions drunk, else waited for; true when it got there.</summary>
    Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default);
}
