namespace D2Dotnet.Tools;

/// <summary>
/// The words after a command's name: its positional arguments in order, and its options (<c>--seed 3CF40E7A</c>,
/// <c>--seed=3CF40E7A</c>, or a bare <c>--stats</c>, which is <c>true</c>). An option's value is the next word unless
/// that word is itself an option or the option is given with <c>=</c>.
/// </summary>
public sealed class DiagnosticArguments
{
    private readonly Dictionary<string, string> _options;

    private DiagnosticArguments(IReadOnlyList<string> positional, Dictionary<string, string> options)
    {
        Positional = positional;
        _options = options;
    }

    /// <summary>No arguments.</summary>
    public static DiagnosticArguments None { get; } = new([], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>The positional arguments, in order.</summary>
    public IReadOnlyList<string> Positional { get; }

    /// <summary>The options given, by name without the dashes.</summary>
    public IReadOnlyCollection<string> OptionNames => _options.Keys;

    /// <summary>Parses <paramref name="words"/> (those after the command's name).</summary>
    /// <param name="words">The words.</param>
    /// <param name="switches">The options that never take a value (a bare flag), so the word after one stays positional.</param>
    public static DiagnosticArguments Parse(IReadOnlyList<string> words, IReadOnlySet<string>? switches = null)
    {
        ArgumentNullException.ThrowIfNull(words);
        var positional = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (!word.StartsWith("--", StringComparison.Ordinal) || word.Length == 2)
            {
                positional.Add(word);
                continue;
            }

            var name = word[2..];
            if (name.IndexOf('=', StringComparison.Ordinal) is var equals and >= 0)
            {
                options[name[..equals]] = name[(equals + 1)..];
                continue;
            }

            if (switches?.Contains(name) != true && i + 1 < words.Count && !words[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                options[name] = words[++i];
                continue;
            }

            options[name] = "true";
        }

        return new DiagnosticArguments(positional, options);
    }

    /// <summary>The positional argument at <paramref name="index"/>, or null when there are fewer.</summary>
    public string? At(int index) => index < Positional.Count ? Positional[index] : null;

    /// <summary>The value of the option <paramref name="name"/> (without dashes), or null when it is not given.</summary>
    public string? Option(string name) => _options.TryGetValue(name, out var value) ? value : null;

    /// <summary>Whether the option <paramref name="name"/> is given and not <c>false</c> or <c>0</c>.</summary>
    public bool Flag(string name) => Option(name) is { } value && value is not ("false" or "0");
}
