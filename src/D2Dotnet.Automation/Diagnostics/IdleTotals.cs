namespace D2Dotnet.Automation.Diagnostics;

/// <summary>The idle stretches added up by what the character waited for, so that many short ones are seen beside one long.</summary>
public sealed class IdleTotals
{
    /// <summary>How often the totals are told.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, (double Milliseconds, int Times)> _causes = new(StringComparer.Ordinal);
    private DateTime? _since;

    /// <summary>Adds a stretch.</summary>
    /// <param name="cause">What the character waited for.</param>
    /// <param name="length">How long the character stood.</param>
    /// <param name="now">The time.</param>
    public void Add(string cause, TimeSpan length, DateTime now)
    {
        _since ??= now - length;
        var (milliseconds, times) = _causes.GetValueOrDefault(cause);
        _causes[cause] = (milliseconds + length.TotalMilliseconds, times + 1);
    }

    /// <summary>The line of the totals once <see cref="Every"/> has passed since they were last told, the six largest; else null.</summary>
    /// <param name="now">The time.</param>
    public string? Line(DateTime now)
    {
        if (_since is not { } since || now - since < Every)
            return null;
        var line = FormattableString.Invariant($"Idle {_causes.Values.Sum(c => c.Milliseconds) / 1000:F0} s of the last {(now - since).TotalMinutes:F0} min: ")
            + string.Join(", ", _causes.OrderByDescending(c => c.Value.Milliseconds).Take(6).Select(c => FormattableString.Invariant($"{c.Key} {c.Value.Milliseconds / 1000:F0} s (x{c.Value.Times})"))) + ".";
        _causes.Clear();
        _since = null;
        return line;
    }
}
