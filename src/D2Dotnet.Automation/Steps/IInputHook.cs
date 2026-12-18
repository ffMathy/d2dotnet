namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The in-game hook, as the code above the input sees it (D2Dotnet.Automation.Windows.InputHook implements it): it
/// answers the game's cursor and Shift reads with the bot's, and blocks the game's own cursor and focus calls.
/// </summary>
/// <remarks>
/// Section 5.2's shape (stage 19 of the architecture's migration): only the aim, Shift and the blocked calls. The writes into
/// the game go through <see cref="D2Dotnet.Memory.IProcessMemoryWriter"/>, the hover through <see cref="IUnitTargeter"/>;
/// the hook's counts of the game's reads and whether the aim is on (diagnostics) stay on the Windows type.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IInputHook"/></example>
public interface IInputHook
{
    /// <summary>The game sees the cursor at <paramref name="screen"/> (screen pixels) until the hook releases it.</summary>
    void Aim((int X, int Y) screen);

    /// <summary>The game sees Shift down (or not).</summary>
    void Shift(bool down);

    /// <summary>How often the game asked to move the real cursor, to clip it, and to take the focus (all blocked).</summary>
    BlockedCalls Blocked { get; }
}

/// <summary>How often the game asked to move the real cursor, to clip it, and to take the focus (all blocked by the hook).</summary>
/// <param name="CursorMoves">Calls of <c>SetCursorPos</c>.</param>
/// <param name="CursorClips">Calls of <c>ClipCursor</c>.</param>
/// <param name="FocusGrabs">Calls of <c>SetForegroundWindow</c>.</param>
public readonly record struct BlockedCalls(int CursorMoves, int CursorClips, int FocusGrabs);
