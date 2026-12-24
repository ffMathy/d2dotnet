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

    /// <summary>Shuts an NPC's open menu, waiting for it to go; a speech still running first, which takes the keys as the menu does.</summary>
    // (Malah's speech ran on past the wait for it, and the character screen's key went unanswered: run3785 15:08:29, 22 December 2026.)
    public static async Task ShutAsync(GameReader reader, IGameInput input, IGameClock clock, CancellationToken cancellationToken)
    {
        if (reader.IsNpcSpeaking())
        {
            input.PressKey(VirtualKeys.Escape);
            await clock.UntilAsync(() => !reader.IsNpcSpeaking(), AtMost, "NpcMenu.Shut", cancellationToken).ConfigureAwait(false);
        }

        if (!reader.IsNpcMenuUp())
            return;
        input.PressKey(VirtualKeys.Escape);
        await clock.UntilAsync(() => !reader.IsNpcMenuUp(), AtMost, "NpcMenu.Shut", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Presses a panel's key with no NPC menu over it, until <paramref name="isOpen"/> or <paramref name="cap"/> has gone by;
    /// again once when an NPC's menu came up meanwhile and took the key. True when the panel is open.
    /// </summary>
    /// <remarks>
    /// A speech let run ends in the NPC's menu: Akara's came up after their Den of Evil speech, the inventory key did nothing,
    /// the identifying failed and the keys after it went into the chat (run3803 16:00:38-16:00:52, 21 December 2026).
    /// </remarks>
    public static async Task<bool> PressAsync(GameReader reader, IGameInput input, IGameClock clock, Action press, Func<bool> isOpen,
        TimeSpan cap, string why, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(press);
        ArgumentNullException.ThrowIfNull(isOpen);
        for (var tries = 0; tries < 2; tries++)
        {
            await ShutAsync(reader, input, clock, cancellationToken).ConfigureAwait(false);
            press();
            await clock.UntilAsync(() => isOpen() || reader.IsNpcMenuUp(), cap, why, cancellationToken).ConfigureAwait(false);
            if (isOpen() || !reader.IsNpcMenuUp())
                break;
        }

        return isOpen();
    }

    /// <summary>Shuts an NPC's open menu, waiting for it to go (for the callers that do not await).</summary>
    public static void Shut(GameReader reader, IGameInput input, IGameClock clock)
    {
        if (!reader.IsNpcMenuUp())
            return;
        input.PressKey(VirtualKeys.Escape);
        clock.Poll(() => !reader.IsNpcMenuUp(), AtMost, "NpcMenu.Shut");
    }
}
