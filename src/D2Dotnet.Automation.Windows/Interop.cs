using System.Runtime.InteropServices;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's Native.cs at stage 17 of the architecture's migration (renamed Interop, made public; unchanged).

/// <summary>
/// The user32 calls the bot needs: the game window and its messages. No real mouse or keyboard input (no SendInput, no
/// SetCursorPos, no SetForegroundWindow): the game is played with window messages and the input hook, unfocused.
/// </summary>
public static partial class Interop
{
    public const int VkShift = 0x10;
    public const int VkEnd = 0x23;
    public const int VkInsert = 0x2D;
    public const int VkEscape = 0x1B;
    public const int VkSpace = 0x20;
    public const int VkReturn = 0x0D;
    public const int VkBack = 0x08;
    public const int VkUp = 0x26;
    public const int VkDown = 0x28;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PointI
    {
        public int X, Y;
    }

    /// <summary>The timer's resolution in milliseconds for this process (1: a sleep of 4 ms lasts 4, not 15.6).</summary>
    [LibraryImport("winmm.dll")]
    public static partial uint timeBeginPeriod(uint milliseconds);

    /// <summary>Ends a <see cref="timeBeginPeriod"/> of the same <paramref name="milliseconds"/> (stage 65: <see cref="ProcessTuning"/>).</summary>
    [LibraryImport("winmm.dll")]
    public static partial uint timeEndPeriod(uint milliseconds);

    /// <summary>
    /// Tells Windows what the calling thread needs kept on (<see cref="EsContinuous"/> with <see cref="EsSystemRequired"/>: no
    /// sleep; with <see cref="EsDisplayRequired"/>: the screen stays on). Ends with the thread.
    /// </summary>
    [LibraryImport("kernel32.dll")]
    public static partial uint SetThreadExecutionState(uint flags);

    public const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001, EsDisplayRequired = 0x00000002;

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint window, out Rect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint window, int command);

    /// <summary>ShowWindow: restores a minimized window without activating it.</summary>
    public const int SwShowNoActivate = 4;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint window, ref PointI point);

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int virtualKey);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    public static partial nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeoutMs, out nint result);

    private const uint SmtoAbortIfHung = 0x0002;

    /// <summary>
    /// Sends a message without waiting for the window to handle it. Messages sent one after the other from one thread are
    /// handled in that order, all in the window's next look at its messages, and before a later
    /// <see cref="Send"/> returns.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "SendNotifyMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SendNotify(nint window, uint message, nint wParam, nint lParam);

    /// <summary>
    /// Sends a message and waits for the window to handle it, at most <paramref name="timeoutMs"/> (SendMessage waits
    /// for ever, and a game busy loading or minimised can keep it waiting); false when it was not handled in time.
    /// </summary>
    public static bool Send(nint window, uint message, nint wParam, nint lParam, uint timeoutMs = 1000) =>
        SendMessageTimeout(window, message, wParam, lParam, SmtoAbortIfHung, timeoutMs, out _) != 0;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out PointI point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint window, ref PointI point);

    // The window's DPI (96 at 100% scaling, 144 at 150%).
    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyW(uint code, uint mapType);

    public static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    public static uint ScanCode(int virtualKey) => MapVirtualKeyW((uint)virtualKey, 0);
}
