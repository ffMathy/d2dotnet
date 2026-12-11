using D2Dotnet.Automation.Steps.Panels;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the mercenary (Town.MercenaryService) and the hunt for runeword
// bases (Items.BaseHunter) moved at stage 39, before what they still call of the bot: the travel between towns
// (Bot.TravelTo: the Traveler is the library's, but reached through the bot's fight-on-the-way wiring), the acts she has
// been in (Bot.HasBeenInAct), the game's seed and difficulty (Bot.Act: the generated act, regenerated when the game
// changes), gold farming asked for (GoldFarmQuest.Request, forwarded to the Farming.IFundsRequests blackboard since stage 52) and the town chores' stow of the
// cursor's item (TownChores.StowCursorItem: the town's inventory chores, which move with the EquipmentService). The
// SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the mercenary and the base hunt still borrow from the SampleBot's bot.</summary>
public interface ILegacyMercenary
{
    /// <summary>Travels to <paramref name="area"/> (waypoint, portal, warps or walking), fighting on the way.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task TravelToAsync(AreaId area, CancellationToken cancellationToken = default);

    /// <summary>True when she has been in <paramref name="act"/> (its town reached), in this difficulty.</summary>
    bool HasBeenInAct(ActId act);

    /// <summary>The difficulty played.</summary>
    Difficulty Difficulty { get; }

    /// <summary>The game's seed (new with each game).</summary>
    uint GameSeed { get; }

    /// <summary>Gold farming asked for: <paramref name="why"/>, until <paramref name="until"/> gold is had.</summary>
    void RequestGold(string why, int until);

    /// <summary>
    /// The item on the cursor (if any) put into the inventory, clicking through <paramref name="ui"/>; dropped where none
    /// is free. True when the cursor is empty.
    /// </summary>
    Task<bool> StowCursorItemAsync(GameUi ui, CancellationToken cancellationToken = default);
}
