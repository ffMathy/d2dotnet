using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// What an item property of the game's tables (<see cref="ItemProperty"/>: a gem's, a set's bonus) puts on an item, as the
/// game stores it: per-level stats in eighths, lengths in frames, chances to cast and charges with their skill in the
/// layer. (<see cref="GameDatabase.StatsOf"/> is what a property is worth to who weighs gear: one middle roll, no
/// chances to cast.)
/// </summary>
internal static class PropertyStats
{
    /// <summary>The stats of <paramref name="property"/>, at the least or (<paramref name="most"/>) the most it rolls.</summary>
    public static IEnumerable<Stat> Of(GameDatabase data, ItemProperty property, bool most = false)
    {
        if (!data.Properties.TryGetValue(property.Code, out var info))
            yield break;
        var value = most ? property.Max : property.Min;
        var parameter = ParameterOf(data, property.Parameter);
        foreach (var (function, name, fixedValue) in info.Effects)
        {
            StatId? named = data.StatIds.TryGetValue(name, out var stat) ? stat : null;
            switch (function)
            {
                case 5:
                    yield return new Stat(StatId.MinDamage, value);
                    break;
                case 6:
                    yield return new Stat(StatId.MaxDamage, value);
                    break;
                case 7:
                    yield return new Stat(StatId.EnhancedDamageMax, value);
                    yield return new Stat(StatId.EnhancedDamage, value);
                    break;
                case 20:
                    yield return new Stat(StatId.Indestructible, 1);
                    break;
                case 10 or 22 when named is { } byLayer && parameter is { } layer:
                    yield return new Stat(byLayer, value, (ushort)layer);
                    break;
                case 11 when named is { } cast && parameter is { } skill:
                    // (Its least is the chance, its most the skill's level.)
                    yield return new Stat(cast, property.Min, (ushort)(skill << 6 | property.Max & 63));
                    break;
                case 19 when named is { } charged && parameter is { } skill:
                    yield return new Stat(charged, property.Min << 8 | property.Min & 0xFF, (ushort)(skill << 6 | property.Max & 63));
                    break;
                case 21 when named is { } perElement:
                    yield return new Stat(perElement, value, (ushort)(parameter ?? fixedValue));
                    break;
                case 24 when named is { } perMonster:
                    yield return new Stat(perMonster, value, (ushort)(parameter ?? 0));
                    break;
                case 15 when named is { } least:
                    yield return new Stat(least, property.Min);
                    break;
                case 16 when named is { } greatest:
                    yield return new Stat(greatest, property.Max);
                    break;
                case 17 when named is { } scaled:
                    yield return new Stat(scaled, (parameter ?? value) * (scaled is StatId.LifePerLevel or StatId.ManaPerLevel ? 256 : 1));
                    break;
                case 12 or 18 or 25 or 36:
                    // A random skill or affix, by the time of day: nothing fixed to tell.
                    break;
                default:
                    if (named is { } plain)
                        yield return new Stat(plain, value);
                    break;
            }
        }
    }

    // A property's parameter: a number, or a skill's name.
    private static int? ParameterOf(GameDatabase data, string parameter) =>
        parameter.Length == 0 ? null
        : int.TryParse(parameter, out var number) ? number
        : data.Skills.FirstOrDefault(s => string.Equals(s.Name, parameter, StringComparison.OrdinalIgnoreCase)) is { } skill ? (int)skill.Id : null;
}
