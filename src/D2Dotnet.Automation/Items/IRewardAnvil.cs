using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>An item handed to a reward giver's anvil.</summary>
/// <remarks>
/// Default <see cref="QuestWeapons"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IRewardAnvil"/></example>
public interface IRewardAnvil
{
    /// <summary>
    /// An item the character can wear that <paramref name="fits"/> handed to <paramref name="giver"/>'s anvil and accepted for the
    /// reward of <paramref name="quest"/> (<paramref name="what"/>: Charsi's imbue, Larzuk's sockets, Anya's
    /// personalizing); false when it could not be.
    /// </summary>
    Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default);
}
