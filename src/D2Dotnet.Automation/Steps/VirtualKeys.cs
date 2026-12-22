using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Moved verbatim from the SampleBot's Bot.KeyOf and Bot.Press at stage 20 of the architecture's migration (Bot.cs:233-249 then),
// as extensions: the key of a binding on KeyBinding, the press of one on IGameInput. Bot kept both as one-line
// forwarders until stage 69. (Section 5.2's VirtualKey type was not made: the input still takes the key as an int,
// as IGameInput.PressKey does.)

/// <summary>The virtual keys of the game's key bindings, and pressing them.</summary>
public static class VirtualKeys
{
    // The keys the panels press (stage 21: were Interop.VkEscape, VkBack and VkReturn of the Windows project).

    /// <summary>Shift: the one key the input hook tells the game is held, however the game asks.</summary>
    public const int Shift = 0x10;

    /// <summary>Esc: closes the open panels.</summary>
    public const int Escape = 0x1B;

    /// <summary>Backspace: clears a digit of the gold dialog's amount.</summary>
    public const int Back = 0x08;

    /// <summary>Enter: confirms the gold dialog, and picks the NPC menu's selected option.</summary>
    public const int Return = 0x0D;

    // Stage 22: the keys the NPC menu is picked with (were Shop.VkHome and Interop.VkDown).

    /// <summary>Home: selects the NPC menu's first option.</summary>
    public const int Home = 0x24;

    /// <summary>Down arrow: selects the NPC menu's next option.</summary>
    public const int Down = 0x28;

    /// <summary>The virtual key of a binding (its primary key, else its secondary), or null when it has none.</summary>
    /// <param name="binding">The binding, as the game's key binding table holds it.</param>
    public static int? VirtualKey(this KeyBinding binding)
    {
        foreach (var key in new[] { binding.Primary, binding.Secondary })
        {
            if (!key.IsNone && key.First is not (0 or 0xFF))
                return key.First;
        }

        return null;
    }

    /// <summary>Presses the key of <paramref name="binding"/>.</summary>
    /// <param name="input">The input the key goes through.</param>
    /// <param name="binding">The binding (force move, a belt slot...).</param>
    /// <exception cref="AutomationStoppedException">The binding has no key: the bot cannot go on without it.</exception>
    public static void Press(this IGameInput input, KeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(input);
        var key = binding.VirtualKey() ?? throw new AutomationStoppedException("A key the bot needs (force move or a belt slot) is not bound.");
        input.PressKey(key);
    }
}
