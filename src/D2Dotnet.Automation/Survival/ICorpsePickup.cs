namespace D2Dotnet.Automation.Survival;

// Stage 69 (step 7) of the architecture's migration: the pickup the corpse's recovery asked of the SampleBot's bot through
// ILegacyDeath (Bot.PickUpCorpseAsync, the CorpsePickup's since step 5). A role, so the recovery takes the pickup late
// (Lazy: the pickup tells the recovery when the corpse is picked up) and its tests a fake of it.

/// <summary>Picks up their corpse.</summary>
/// <remarks>
/// Default <see cref="CorpsePickup"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="ICorpsePickup"/></example>
public interface ICorpsePickup
{
    /// <summary>Picks up their corpse when one lies near (in town after a new game).</summary>
    Task PickUpCorpseAsync(CancellationToken cancellationToken = default);
}
