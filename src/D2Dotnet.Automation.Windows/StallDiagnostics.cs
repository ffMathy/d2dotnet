using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot at stage 69 (step 3) of the architecture's migration, with its comments: Bot.Walk's
// StallInput, and ILegacyMovement.WatchInput's snapshot of the hook's call counts at a step's start (Bot.Teleport.cs).
// The reader, input, aim, window, hook and key bindings are given to it.

/// <summary>
/// What the game makes of the bot's input while a walk stalls: the hook's counts of the game's reads, what it hovers,
/// whether the aim reaches a unit near them, the move key and the window.
/// </summary>
public sealed class StallDiagnostics : IStallWatch
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IScreenAim _aim;
    private readonly GameWindow _window;
    private readonly InputHook? _hook;
    private readonly KeyBindingsCache _keys;

    /// <summary>The diagnostics of a stall, read through <paramref name="reader"/> and <paramref name="hook"/>.</summary>
    /// <param name="reader">The hovered unit and the units near them.</param>
    /// <param name="input">Peeks at what the aim hovers.</param>
    /// <param name="aim">Where a unit is aimed at on the window.</param>
    /// <param name="window">The game's window.</param>
    /// <param name="hook">The hook in the game (its counts of the game's reads), or null without one.</param>
    /// <param name="keys">The force move key.</param>
    public StallDiagnostics(GameReader reader, IGameInput input, IScreenAim aim, GameWindow window, InputHook? hook, KeyBindingsCache keys)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(keys);
        (_reader, _input, _aim, _window, _hook, _keys) = (reader, input, aim, window, hook, keys);
    }

    /// <summary>
    /// Takes the hook's counts now (a walk step's start), and returns what the game made of the input since, for a player
    /// read when the step stalls.
    /// </summary>
    public Func<MainPlayer, string> Watch()
    {
        var callsAtStart = _hook?.Calls();
        return player => StallInput(player, callsAtStart);
    }

    // What the game makes of the bot's input while a walk stalls (mode 5 for 40 s after a swap, every move key ignored
    // until a new game, cause not yet known): its reads of the cursor and keys since the step began, what it hovers,
    // whether the aim reaches it (a town NPC near their peeked at), the move key, the window.
    private string StallInput(MainPlayer player, (int Cursor, int KeyState, int AsyncKeyState, int CursorInfo, int MessagePos, int KeyboardState, int RawInput)? callsAtStart)
    {
        var reader = _reader;
        var window = _window;
        var hover = reader.ReadHover();
        var npc = reader.ReadMonsters().Where(m => player.Position.DistanceTo(m.Position) is > 2 and < 16)
            .OrderBy(m => player.Position.DistanceTo(m.Position)).FirstOrDefault();
        var peeked = npc is null ? "no unit near to peek at"
            : _input.Peek(_aim.Aim(player.Position, npc.Position, window.AimHeight), reader.ReadHover) is { } h
                ? $"peeking at {npc.Class} {npc.Id} hovers {h.Type} {h.Id}{(h.Id == npc.Id ? " (it)" : " (not it)")}"
                : $"peeking at {npc.Class} {npc.Id} hovers nothing";
        var reads = _hook is { } installed && callsAtStart is { } was && installed.Calls() is var now
            ? $"the game's reads since the step began: cursor {now.Cursor - was.Cursor}, cursor info {now.CursorInfo - was.CursorInfo}, "
              + $"message pos {now.MessagePos - was.MessagePos}, key state {now.KeyState - was.KeyState}, async key state "
              + $"{now.AsyncKeyState - was.AsyncKeyState}, keyboard state {now.KeyboardState - was.KeyboardState}, raw input "
              + $"{now.RawInput - was.RawInput}; aim told {installed.AimOn}"
            : "no hook";
        return $"{reads}; hovered "
               + $"{(hover is { } it ? $"{it.Type} {it.Id}" : "nothing")}; {peeked}; force move key 0x{_keys.Keys.ForceMove.VirtualKey():X2}; "
               + $"window foreground {Interop.GetForegroundWindow() == window.Handle}, minimized {Interop.IsIconic(window.Handle)}, "
               + $"client {window.ClientArea()}";
    }
}
