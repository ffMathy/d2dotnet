using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>How the base of a runeword gets the sockets it needs.</summary>
public enum SocketRoute
{
    /// <summary>It has them.</summary>
    Socketed,

    /// <summary>Plain: Larzuk's reward for the siege of Harrogath gives it the most its kind and level can have.</summary>
    Larzuk,

    /// <summary>Plain: the Horadric Cube's recipe rolls them, the wanted count at even chances or better.</summary>
    Cube,
}

/// <summary>The base that Larzuk's sockets are for.</summary>
/// <remarks>
/// Default <see cref="RunewordPlanner"/>: a plain base that gets exactly the sockets of the best runeword their runes make, or
/// none (the reward keeps until the character has one). Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="ISocketBases"/></example>
public interface ISocketBases
{
    /// <summary>The item to hand to Larzuk, carried or in the stash, which it is taken out of first; null to leave the reward waiting.</summary>
    Item? ForLarzuk();

    /// <summary>
    /// True for a gem (of any grade) of the colour whose perfect one the cube needs to put sockets in a base wanted: not used
    /// for rejuvenations while another colour is there, and combined upwards.
    /// </summary>
    bool KeepsGem(ItemId gem) => false;
}
