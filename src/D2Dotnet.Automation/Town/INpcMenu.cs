using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>A row of an NPC's menu picked.</summary>
/// <remarks>
/// Default <see cref="ShopService"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what asks
/// for the interface; the services that use more of the class keep the library's, unless that class is registered
/// too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="INpcMenu"/></example>
public interface INpcMenu
{
    /// <summary>Picks the NPC's menu row <paramref name="option"/>, by the keys, else by clicks, until <paramref name="done"/> holds; false when it never did.</summary>
    Task<bool> ChooseOptionUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken);

    /// <summary>Picks the NPC's menu row <paramref name="option"/> (0 is the first) with the keys, until <paramref name="done"/> holds.</summary>
    Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default);
}
