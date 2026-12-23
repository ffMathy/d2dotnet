using System.Globalization;

namespace D2Dotnet.Data;

/// <summary>
/// A formula of skills.txt worked out: <c>min((par5 + lvl -1), par6)</c>, <c>ln12+skill('Redemption'.blvl)*par8</c>,
/// <c>((lvl &lt; 5) ? 0 : ((lvl-4) * par4))</c>. Whole numbers, as the game reckons.
/// </summary>
/// <param name="text">The formula.</param>
/// <param name="parameter">The row's parameter of a number (par1).</param>
/// <param name="level">The skill's level (lvl).</param>
/// <param name="points">The points spent in a skill of a name (blvl).</param>
internal sealed class SkillFormula(string text, Func<int, int> parameter, int level, Func<string, int> points)
{
    private int _at;

    /// <summary>What the formula comes to; null for one with something in it that is not known here.</summary>
    public int? Value()
    {
        try
        {
            _at = 0;
            var value = Choice();
            Skip();
            return _at == text.Length ? (int)Math.Clamp(value, int.MinValue, int.MaxValue) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private long Choice()
    {
        var value = Compared();
        if (!Take("?"))
            return value;
        var yes = Choice();
        Need(":");
        var no = Choice();
        return value != 0 ? yes : no;
    }

    private long Compared()
    {
        var left = Sum();
        foreach (var sign in (ReadOnlySpan<string>)["<=", ">=", "==", "!=", "<", ">"])
        {
            if (!Take(sign))
                continue;
            var right = Sum();
            return sign switch
            {
                "<=" => left <= right,
                ">=" => left >= right,
                "==" => left == right,
                "!=" => left != right,
                "<" => left < right,
                _ => left > right,
            } ? 1 : 0;
        }

        return left;
    }

    private long Sum()
    {
        var value = Product();
        while (true)
        {
            if (Take("+"))
                value += Product();
            else if (Take("-"))
                value -= Product();
            else
                return value;
        }
    }

    private long Product()
    {
        var value = Single();
        while (true)
        {
            if (Take("*"))
                value *= Single();
            else if (Take("/"))
                value = Single() is var by and not 0 ? value / by : 0;
            else
                return value;
        }
    }

    private long Single()
    {
        if (Take("-"))
            return -Single();
        if (Take("("))
        {
            var inner = Choice();
            Need(")");
            return inner;
        }

        Skip();
        if (_at < text.Length && char.IsAsciiDigit(text[_at]))
            return Number();
        var from = _at;
        while (_at < text.Length && char.IsAsciiLetter(text[_at]))
            _at++;
        switch (text[from.._at])
        {
            case "lvl":
                return level;
            case "par":
                return parameter((int)Number());
            // "ln12": the first parameter, and the second for each level past the first.
            case "ln" when Two() is var (first, step):
                return parameter(first) + (long)parameter(step) * (level - 1);
            // "dm12": from the first parameter towards the second, each level bringing less.
            case "dm" when Two() is var (least, most):
                return parameter(least) + 110L * level / (level + 6) * (parameter(most) - parameter(least)) / 100;
            case "min":
                return Pair(Math.Min);
            case "max":
                return Pair(Math.Max);
            case "skill":
                return Points();
            default:
                throw new FormatException(text);
        }
    }

    private long Pair(Func<long, long, long> of)
    {
        Need("(");
        var first = Choice();
        Need(",");
        var second = Choice();
        Need(")");
        return of(first, second);
    }

    // skill('Sacrifice'.blvl): the points spent in it. (Its other fields, a level with what items add, are not known here.)
    private long Points()
    {
        Need("('");
        var end = text.IndexOf('\'', _at);
        if (end < 0)
            throw new FormatException(text);
        var name = text[_at..end];
        _at = end;
        Need("'.blvl)");
        return points(name);
    }

    private (int First, int Second) Two()
    {
        if (_at + 2 > text.Length || !char.IsAsciiDigit(text[_at]) || !char.IsAsciiDigit(text[_at + 1]))
            throw new FormatException(text);
        _at += 2;
        return (text[_at - 2] - '0', text[_at - 1] - '0');
    }

    private long Number()
    {
        var from = _at;
        while (_at < text.Length && char.IsAsciiDigit(text[_at]))
            _at++;
        return long.TryParse(text.AsSpan(from, _at - from), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw new FormatException(text);
    }

    private bool Take(string sign)
    {
        Skip();
        if (string.CompareOrdinal(text, _at, sign, 0, sign.Length) != 0)
            return false;
        _at += sign.Length;
        return true;
    }

    private void Need(string sign)
    {
        if (!Take(sign))
            throw new FormatException(text);
    }

    private void Skip()
    {
        while (_at < text.Length && text[_at] is (' ' or '"'))
            _at++;
    }
}
