using D2Dotnet.Automation.World;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Whether the game casts a spell at a spot from where the caster stands: some (a Meteor, a Blizzard, a Fire Wall) it refuses
/// without a word when a wall or a shut door lies on the line there, and the mana and the blast never go.
/// </summary>
/// <remarks>
/// skills.txt's <c>LineOfSight</c> says which: 4, the missile barriers and doors, for those three; a Fire Ball and a Teleport have
/// none (the D2R Data Guide, locbones.github.io/D2R_DataGuide, read 14 December 2026). In the Great Marsh 18 of 36 Meteors
/// aimed at a spot were not cast, half a second each.
/// </remarks>
public sealed class SpotLine
{
    private readonly Func<SkillTraits> _traits;
    private readonly IPlayerGrid _grid;

    /// <summary>The lines over the level the character stands in.</summary>
    /// <param name="traits">Which spells need one.</param>
    /// <param name="grid">The level's collision.</param>
    public SpotLine(Func<SkillTraits> traits, IPlayerGrid grid)
    {
        ArgumentNullException.ThrowIfNull(traits);
        ArgumentNullException.ThrowIfNull(grid);
        (_traits, _grid) = (traits, grid);
    }

    /// <summary>True when the game casts <paramref name="skill"/> at <paramref name="at"/> for one standing at <paramref name="from"/>.</summary>
    public bool Open(SkillId skill, Point from, Point at) => _traits().Find(skill)?.NeedsLine != true || _grid.GridHere().IsLineClear(from, at);
}
