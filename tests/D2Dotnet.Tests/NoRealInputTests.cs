using System.Text.RegularExpressions;

namespace D2Dotnet.Tests;

/// <summary>
/// The rule: the bot plays the game in the background, unfocused, and never moves the player's real mouse or types on
/// their keyboard. All its input is window messages to the game and the input hook in the game (which answers the
/// game's cursor reads with the bot's aim and blocks the game's own <c>SetCursorPos</c>, <c>ClipCursor</c> and
/// <c>SetForegroundWindow</c>). No source file may call an API that moves the real pointer, sends real input, or takes
/// the focus; the input hook names them only to find and block them in the game.
/// </summary>
public class NoRealInputTests
{
    // The APIs that move the real pointer, inject real input or bring a window to the front.
    private static readonly Regex Forbidden = new(
        @"\b(SetCursorPos|SetPhysicalCursorPos|SendInput|mouse_event|keybd_event|ClipCursor|SetForegroundWindow|BringWindowToTop|SwitchToThisWindow|BlockInput|SetActiveWindow|SetFocus)\b|Cursor\.Position\s*=|AllowSetForegroundWindow",
        RegexOptions.Compiled);

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "D2Dotnet.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"D2Dotnet.slnx not found above {AppContext.BaseDirectory}");
    }

    [Fact]
    public void NoSourceFile_MovesTheRealMouse_SendsRealInput_OrTakesTheFocus()
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var offences = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;
            var hook = Path.GetFileName(file) == "InputHook.cs";
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                // Comments may name them (to say they are not used).
                var code = lines[i];
                var comment = code.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0)
                    code = code[..comment];
                if (!Forbidden.IsMatch(code))
                    continue;
                // The input hook looks them up in user32 to block them in the game: GetProcAddress(user32, "SetCursorPos").
                if (hook && code.Contains("GetProcAddress(", StringComparison.Ordinal))
                    continue;
                // The hook's own names for its slots and counters (SetCursorPosStub, Blocked().SetCursorPos) are not calls.
                if (hook && !code.Contains("DllImport", StringComparison.Ordinal) && !code.Contains("LibraryImport", StringComparison.Ordinal)
                    && !Regex.IsMatch(code, @"\b(SetCursorPos|ClipCursor|SetForegroundWindow)\s*\("))
                    continue;
                offences.Add($"{Path.GetRelativePath(src, file)}:{i + 1}: {lines[i].Trim()}");
            }
        }

        Assert.True(offences.Count == 0,
            "Real input is not allowed (the bot must play unfocused with window messages and the input hook):\n" + string.Join("\n", offences));
    }
}
