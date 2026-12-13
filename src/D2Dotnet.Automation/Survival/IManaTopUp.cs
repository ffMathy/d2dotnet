namespace D2Dotnet.Automation.Survival;

// Stage 69 (step 16) of docs/architecture.md: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>Her mana topped up before something that needs a lot of it.</summary>
public interface IManaTopUp
{
    /// <summary>Mana up to <paramref name="percent"/>: potions drunk, else waited for; true when it got there.</summary>
    Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default);
}
