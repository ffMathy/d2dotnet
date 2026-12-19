using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

/// <summary>
/// An NPC's menu ("Talk / Trade / Cancel") left open takes no panel key: shut with Esc before a panel is opened by its key.
/// </summary>
// (Jerhyn's menu open at the start in Lut Gholein: the skill tree's T went unanswered and the bot stopped, twice in a row,
// run3625 and run3626, 19 December 2026. The one place for every panel opened by a key: GameUi's panels, the inventory,
// the quest log.)
internal static class NpcMenu
{
    // How long the game takes to take the menu down is read from it; this caps a key it missed.
    private static readonly TimeSpan AtMost = TimeSpan.FromSeconds(1);

    /// <summary>Shuts an NPC's open menu, waiting for it to go.</summary>
    public static async Task ShutAsync(GameReader reader, IGameInput input, IGameClock clock, CancellationToken cancellationToken)
    {
        if (!reader.ReadMenus().NpcInteract)
            return;
        input.PressKey(VirtualKeys.Escape);
        await clock.UntilAsync(() => !reader.ReadMenus().NpcInteract, AtMost, "NpcMenu.Shut", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Shuts an NPC's open menu, waiting for it to go (for the callers that do not await).</summary>
    public static void Shut(GameReader reader, IGameInput input, IGameClock clock)
    {
        if (!reader.ReadMenus().NpcInteract)
            return;
        input.PressKey(VirtualKeys.Escape);
        clock.Poll(() => !reader.ReadMenus().NpcInteract, AtMost, "NpcMenu.Shut");
    }
}
