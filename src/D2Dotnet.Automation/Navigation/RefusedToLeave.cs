using D2Dotnet.Automation.Items;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// What the game's memory shows of a character the game will not let leave: a waypoint of theirs or a town portal that does nothing.
/// For the log, to find why.
/// </summary>
internal static class RefusedToLeave
{
    /// <summary>Their mode and states, the panels open, what is on the cursor and the bag's room.</summary>
    public static string Of(GameReader reader, MainPlayer me)
    {
        var items = reader.ReadInventory().Items;
        var held = items.Where(i => i.Location == ItemLocation.Cursor).Select(i => i.Class.ToString()).DefaultIfEmpty("nothing");
        var open = reader.ReadMenus().ToString().Split(',', '{', '}').Where(p => p.Contains("= True", StringComparison.Ordinal)).Select(p => p.Split('=')[0].Trim());
        return $"mode {me.Mode}, states [{string.Join(", ", me.States)}], panels open [{string.Join(", ", open)}], on the cursor {string.Join(", ", held)}, "
               + $"{InventoryRoom.FreeCellsOf([.. items.Where(i => i.Location == ItemLocation.Inventory)])} cells of the bag free";
    }
}
