using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// A skill that takes a share of the life left of everything round the caster (the Sorceress's Static Field), as skills.txt
/// has it.
/// </summary>
/// <param name="Percent">The share of the life left a cast takes, before resistance.</param>
/// <param name="Reach">How far it reaches at level 1 (subtiles).</param>
/// <param name="ReachPerLevel">What each level past the first adds to the reach.</param>
/// <param name="Element">The element whose resistance lowers the share.</param>
public sealed record ShareOfLife(int Percent, int Reach, int ReachPerLevel, Element Element)
{
    // skills.txt's srvdofunc of a skill of this kind (Static Field is the only one of them).
    private const int ServerFunction = 20;

    /// <summary>How far it reaches at <paramref name="level"/> (subtiles); 0 at level 0.</summary>
    public int ReachAt(int level) => level < 1 ? 0 : Reach + ReachPerLevel * (level - 1);

    /// <summary>What skills.txt says of <paramref name="skill"/>; null for one that is not of this kind.</summary>
    public static ShareOfLife? Of(GameDatabase data, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(data);
        var table = data.GetRequiredTable("skills");
        var id = table.FindColumn("*Id", "Id");
        for (var row = 0; row < table.RowCount; row++)
        {
            if (id < 0 || !table.TryGetInt64(row, id, out var value) || (SkillId)value != skill || table.GetInt32(row, "srvdofunc") != ServerFunction)
                continue;
            return SkillTraits.ElementOf(table.GetString(row, "EType")) is { } element
                ? new ShareOfLife(table.GetInt32(row, "Param4"), table.GetInt32(row, "Param1"), table.GetInt32(row, "Param2"), element)
                : null;
        }

        return null;
    }

    /// <summary>The percent of its life under which no monster is brought by such a skill (difficultylevels.txt: 0 in Normal).</summary>
    public static int Floor(GameDatabase data, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.GetRequiredTable("difficultylevels").GetInt32((int)difficulty, "StaticFieldMin");
    }
}
