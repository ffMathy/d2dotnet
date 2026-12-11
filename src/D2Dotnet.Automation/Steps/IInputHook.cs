namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The hooks in the game, as the code above the input sees them (D2Dotnet.Automation.Windows.InputHook implements it):
/// the game told the bot's aim and Shift, bytes written into the game, and the counts of what the hooks answered and
/// blocked. Its members are <c>InputHook</c>'s public ones, unchanged (stage 17 of docs/architecture.md: the move keeps
/// <see cref="IGameInput.Hook"/>, and this OS-neutral project cannot see the Windows type). Stage 19 narrows it to the
/// aim, Shift and the blocked calls of section 5.2, the writes going to <c>IProcessMemoryWriter</c> and the hover to
/// <c>IUnitTargeter</c>.
/// </summary>
public interface IInputHook
{
    /// <summary>The game sees the cursor at <paramref name="screen"/> (screen pixels) until <see cref="Release"/>.</summary>
    void Aim((int X, int Y) screen);

    /// <summary>The game sees Shift down (or not).</summary>
    void Shift(bool down);

    /// <summary>Writes bytes at an address of the game (data the game reads, such as the hovered unit).</summary>
    void WriteGame(nuint address, byte[] data);

    /// <summary>The game sees the real cursor and keyboard again.</summary>
    void Release();

    /// <summary>How often the game asked to move the real cursor, to clip it, and to take the focus (all blocked).</summary>
    (int CursorMoves, int CursorClips, int FocusGrabs) Blocked();

    /// <summary>Whether the game is told the bot's aim (else it sees the real cursor).</summary>
    bool AimOn { get; }

    /// <summary>How often the game called GetCursorPos, GetKeyState and GetAsyncKeyState through the hooks.</summary>
    (int Cursor, int KeyState, int AsyncKeyState, int CursorInfo, int MessagePos, int KeyboardState, int RawInput) Calls();
}
