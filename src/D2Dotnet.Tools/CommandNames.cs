namespace D2Dotnet.Tools;

/// <summary>How a command is picked by its words: the longest name the first words spell, its words ignoring case.</summary>
internal static class CommandNames
{
    /// <summary>The command of <paramref name="commands"/> the first <paramref name="words"/> name (the longest such name), and how many words its name took; null if none.</summary>
    public static (T Command, int Words)? Find<T>(IEnumerable<T> commands, Func<T, string> nameOf, IReadOnlyList<string> words)
        where T : class =>
        commands
            .Select(c => (Command: c, Words: nameOf(c).Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Where(c => c.Words.Length <= words.Count
                        && c.Words.Select((w, i) => string.Equals(w, words[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
            .OrderByDescending(c => c.Words.Length)
            .Select(c => ((T, int)?)(c.Command, c.Words.Length))
            .FirstOrDefault();

    /// <summary>Throws when two of <paramref name="names"/> are the same (ignoring case).</summary>
    public static void RefuseDuplicates(IEnumerable<string> names, string parameter)
    {
        foreach (var name in names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            throw new ArgumentException($"Two commands are named \"{name.Key}\".", parameter);
    }
}
