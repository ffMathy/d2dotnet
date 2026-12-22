namespace D2Dotnet.Automation.Items;

// Stage 69 (step 17) of the architecture's migration: a role of its own so the boss runs' tests fake it (convention (d), as at
// steps 15 and 16); the Countess runs took it from the SampleBot's bot through ILegacyFarming. The RunewordPlanner
// implements it.

/// <summary>The runeword their Countess runs are for.</summary>
/// <remarks>
/// Default <see cref="RunewordPlanner"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="ICountessTargets"/></example>
public interface ICountessTargets
{
    /// <summary>
    /// The most worth farming of the runewords the Countess's drops would easily complete at
    /// <paramref name="difficulty"/> (about <paramref name="maxRuns"/> runs or fewer), clearly better
    /// (<paramref name="minGain"/>) than what the character or the mercenary wears; null when there is none.
    /// </summary>
    CountessRunewordPlan? CountessTarget(Difficulty difficulty, double minGain, double maxRuns = 30);
}
