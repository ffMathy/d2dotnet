namespace D2Dotnet.Game;

/// <summary>
/// What the defence of a whole outfit is worth to who wears it, in points of life: worked out at each step of defence, straight
/// between two, the last one's beyond them.
/// </summary>
public sealed class DefenseWorth
{
    private readonly int _step;
    private readonly double[] _worth;

    /// <summary>The worths at 0, <paramref name="step"/>, twice it and so on; one less than that before it counts as that.</summary>
    /// <param name="step">The defence between two.</param>
    /// <param name="worth">What each is worth.</param>
    public DefenseWorth(int step, IEnumerable<double> worth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(step, 1);
        ArgumentNullException.ThrowIfNull(worth);
        _step = step;
        var most = 0.0;
        _worth = [.. worth.Select(w => most = Math.Max(most, w))];
        for (var i = 1; i < _worth.Length; i++)
            Steepest = Math.Max(Steepest, (_worth[i] - _worth[i - 1]) / step);
    }

    /// <summary>Worth nothing.</summary>
    public static DefenseWorth None { get; } = new(1, [0]);

    /// <summary>The most one point adds anywhere.</summary>
    public double Steepest { get; }

    /// <summary>What so much defence is worth; nothing for none or less.</summary>
    public double Of(int defense)
    {
        if (defense <= 0 || _worth.Length < 2)
            return 0;
        var at = defense / _step;
        return at >= _worth.Length - 1 ? _worth[^1] : _worth[at] + (_worth[at + 1] - _worth[at]) * (defense % _step) / _step;
    }
}
