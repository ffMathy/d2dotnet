using System.Text;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Interrupts stay exceptions, and are never swallowed (docs/architecture.md, principle 11). <c>LowLife</c>,
/// <c>NeedTown</c>, <c>TooDangerous</c>, <c>Died</c>, <c>Stuck</c> and <c>Stopped</c> are thrown from deep inside walks
/// and fights, and hundreds of fixes count on them reaching the code that handles them. A catch of every exception
/// (<c>catch</c>, <c>catch (Exception)</c>) takes them too, unless its filter lets them pass: it must carry
/// <c>when (e is not AutomationInterruptedException)</c> (the family's base from stage 51), or, until then, a filter
/// that rejects each interrupt by name, or one that accepts only named exceptions that are none of them
/// (<c>when (e is IOException or UnauthorizedAccessException)</c>). Read over the automation sources: the SampleBot
/// (where the automation code is until it moves) and the automation projects once they exist. The catches of an
/// interrupt by name are listed too: only an <c>IInterruptHandler</c> may catch one, once stage 51 has made them.
/// Report-only until stage 51.
/// </summary>
public sealed class NoSwallowedInterruptsTests(ITestOutputHelper output)
{
    private const bool Enforcing = false;

    private static readonly string[] Projects = ["SampleBot", "D2Dotnet.Automation", "D2Dotnet.Automation.Windows"];

    // The interrupts today (SampleBot, Bot.Exceptions.cs) and their base from stage 51. Stuck is a BotStopped.
    private static readonly string[] Interrupts = ["BotStopped", "LowLife", "NeedTown", "TooDangerous", "Died", "Stuck"];

    private const string InterruptBase = "AutomationInterruptedException";

    private static readonly Regex CatchKeyword = new(@"\bcatch\b");

    // A filter that accepts only named exceptions: "e is A or B or C".
    private static readonly Regex OnlyNamed = new(@"^\s*\w+\s+is\s+([\w.]+(?:\s+or\s+[\w.]+)*)\s*$");

    [Fact]
    public void No_catch_of_every_exception_swallows_an_interrupt()
    {
        var offences = new List<string>();
        var byName = new List<string>();
        var catches = 0;
        foreach (var file in ArchitectureRule.SourcesOf(Projects))
        {
            var code = CodeOnly(File.ReadAllText(file));
            foreach (Match match in CatchKeyword.Matches(code))
            {
                catches++;
                var (declaration, filter) = Clause(code, match.Index + match.Length);
                var where = $"{ArchitectureRule.Shown(file)}:{LineOf(code, match.Index)}";
                var type = declaration is null ? null : declaration.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (type is not null && Interrupts.Contains(type.Split('.')[^1]))
                {
                    byName.Add($"{where}: catches {type} (only an IInterruptHandler may, from stage 51)");
                    continue;
                }

                if (type is not null && type is not ("Exception" or "System.Exception"))
                    continue;
                if (LetsInterruptsPass(filter))
                    continue;
                // "catch (Exception e) when (e is LowLife or TooDangerous)" catches those interrupts by name.
                if (filter is not null && OnlyNamed.Match(filter) is { Success: true } named
                    && Names(named.Groups[1].Value).All(Interrupts.Contains))
                {
                    byName.Add($"{where}: catches {string.Join(" or ", Names(named.Groups[1].Value))} (only an IInterruptHandler may, from stage 51)");
                    continue;
                }

                var shown = declaration is null ? "catch" : $"catch ({declaration.Trim()})";
                offences.Add(filter is null
                    ? $"{where}: {shown} with no filter takes the interrupts"
                    : $"{where}: {shown} when ({Squeeze(filter)}) takes some interrupts");
            }
        }

        var summary = $"{catches} catch clause(s) read: {offences.Count} take every exception, interrupts included; "
                      + $"{byName.Count} catch an interrupt by name";
        ArchitectureRule.Report(output, nameof(NoSwallowedInterruptsTests), Enforcing, summary, [.. offences, .. byName]);
    }

    private static bool LetsInterruptsPass(string? filter)
    {
        if (filter is null)
            return false;
        if (Regex.IsMatch(filter, $@"\bis\s+not\s+(?:[\w.]+\.)?{InterruptBase}\b"))
            return true;
        // Each interrupt rejected by name: "e is not (BotStopped or LowLife or ...)".
        var not = Regex.Match(filter, @"\bis\s+not\s+\(?([\w.\s]+?)\)?\s*$");
        if (not.Success)
        {
            var rejected = Names(not.Groups[1].Value);
            if (rejected.Contains("BotStopped") && Interrupts.Where(i => i != "Stuck").All(rejected.Contains))
                return true;
        }

        // Only named exceptions, none an interrupt (nor Exception itself).
        var only = OnlyNamed.Match(filter);
        return only.Success && Names(only.Groups[1].Value).All(n => !Interrupts.Contains(n) && n != "Exception" && n != InterruptBase);
    }

    private static HashSet<string> Names(string list) =>
        list.Split(["or"], StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Trim().Split('.')[^1])
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

    // After "catch": the declaration in parentheses (null for a bare catch) and the when filter (null for none).
    private static (string? Declaration, string? Filter) Clause(string code, int at)
    {
        at = SkipSpace(code, at);
        string? declaration = null;
        if (at < code.Length && code[at] == '(')
        {
            var end = Closing(code, at);
            declaration = code[(at + 1)..end];
            at = SkipSpace(code, end + 1);
        }

        if (at + 4 <= code.Length && code.AsSpan(at, 4).SequenceEqual("when") && (at + 4 == code.Length || !char.IsLetterOrDigit(code[at + 4])))
        {
            at = SkipSpace(code, at + 4);
            if (at < code.Length && code[at] == '(')
                return (declaration, code[(at + 1)..Closing(code, at)]);
        }

        return (declaration, null);
    }

    private static int SkipSpace(string code, int at)
    {
        while (at < code.Length && char.IsWhiteSpace(code[at]))
            at++;
        return at;
    }

    private static int Closing(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '(')
                depth++;
            else if (code[i] == ')' && --depth == 0)
                return i;
        }

        return code.Length - 1;
    }

    // The source with comments, strings and characters blanked (lines kept), so a "catch" in them is not read.
    private static string CodeOnly(string text)
    {
        var code = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                for (; i < text.Length && text[i] != '\n'; i++)
                    code.Append(' ');
                if (i < text.Length)
                    code.Append('\n');
                continue;
            }

            if (c == '/' && next == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? text.Length : end + 2;
                Blank(text, i, end, code);
                i = end - 1;
                continue;
            }

            if (c == '"' || c == '\'')
            {
                var end = EndOfLiteral(text, i);
                Blank(text, i, end, code);
                i = end - 1;
                continue;
            }

            code.Append(c);
        }

        return code.ToString();
    }

    // The end (exclusive) of the string or character literal at i: verbatim (@"..."), raw ("""...""") or regular.
    private static int EndOfLiteral(string text, int i)
    {
        var quote = text[i];
        var verbatim = quote == '"' && i > 0 && (text[i - 1] == '@' || (text[i - 1] == '$' && i > 1 && text[i - 2] == '@'));
        if (quote == '"' && text.AsSpan(i).StartsWith("\"\"\""))
        {
            var run = 0;
            while (i + run < text.Length && text[i + run] == '"')
                run++;
            var close = text.IndexOf(new string('"', run), i + run, StringComparison.Ordinal);
            return close < 0 ? text.Length : close + run;
        }

        for (var j = i + 1; j < text.Length; j++)
        {
            if (verbatim)
            {
                if (text[j] == '"')
                {
                    if (j + 1 < text.Length && text[j + 1] == '"')
                        j++;
                    else
                        return j + 1;
                }
            }
            else if (text[j] == '\\')
                j++;
            else if (text[j] == quote || text[j] == '\n')
                return j + 1;
        }

        return text.Length;
    }

    private static void Blank(string text, int from, int to, StringBuilder code)
    {
        for (var k = from; k < to; k++)
            code.Append(text[k] == '\n' ? '\n' : ' ');
    }

    private static string Squeeze(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
