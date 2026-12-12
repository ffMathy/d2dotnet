namespace D2Dotnet.Automation.Town;

// Stage 69 (step 10) of docs/architecture.md: the mercenary's kind the fight checks at each tick, asked of the SampleBot's
// bot through ILegacyFight.CheckMercenaryKind (TownChores.CheckMercenaryKind, the MercenaryService's). A role, so the fight
// takes the mercenary late (Lazy: his hire and gear go through the town's shops) and its tests a fake of it.

/// <summary>Whether the mercenary beside her is of the kind her class keeps.</summary>
public interface IMercenaryKindCheck
{
    /// <summary>Out of town, with the mercenary beside her for a while: whether he is of the class's kind (cheap; called often).</summary>
    void CheckMercenaryKind();
}
