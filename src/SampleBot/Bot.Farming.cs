using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using Microsoft.Extensions.DependencyInjection;

// Stage 69 (step 17) of docs/architecture.md: the ILegacyFarming seam is retired; the farm runs (the library's
// Farming.GoldFarmRun and BossRun, made by the QuestRunner) take the library's roles. What is left is the provider's.
internal sealed partial class Bot
{
    /// <summary>
    /// The purchases waiting for gold, and the farming: one for the bot (stage 69: was the static GoldFarmQuest.Funds), read
    /// by the goal runner's selector and answered by the gold farming.
    /// </summary>
    // (Stage 69, step 5: its farming flag kept on the field's mode too, which the RepairService reads; step 17: the provider's.)
    public FundsRequests Funds => field ??= _services.GetRequiredService<FundsRequests>();

    /// <summary>The areas that drove her out while levelling, kept across restarts (stage 69, step 17: the provider's).</summary>
    public AreaDifficultyMemory AreaDifficulty => field ??= _services.GetRequiredService<AreaDifficultyMemory>();
}
