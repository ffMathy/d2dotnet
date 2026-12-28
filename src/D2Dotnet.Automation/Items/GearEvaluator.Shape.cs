using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>Gear that turns its wearer into something that cannot cast: worn by nobody who fights with skills.</summary>
// (Delirium's "1% Chance to cast level 50 Delirium when struck" made a Druid a bone fetish for the minute the table gives it: Tornado, Oak Sage and the
// bear all refused ("I can't"), some thirty seconds stood among five that shot at them; run4325 07:40:38-07:41:10, 28 December 2026. What it does:
// wikiwiki.jp/diablo2r/RW%20Delirium (about a minute, only a plain headbutt left), rpgstash.com/blog/delirium-runeword-d2r-25 (no ability usable but a
// Druid's own shapes). No guide found says what it does to a mercenary: their gear is weighed as before.)
public sealed partial class GearEvaluator
{
    private readonly ConditionalWeakTable<StatList, StrongBox<bool>> _takesShape = new();
    private HashSet<int>? _shapeSkills;

    /// <summary>What such a piece is worth less: more than any outfit, as without their skills they have no attack.</summary>
    internal const double ShapeTaken = WeaponFitWorth;

    /// <summary>True for an item that may cast a shape on its wearer in which their skills are refused.</summary>
    internal bool TakesTheirShape(Item item) => _takesShape.GetValue(item.Stats, _ => new StrongBox<bool>(CastsAShape(item))).Value;

    private bool CastsAShape(Item item)
    {
        var shapes = _shapeSkills ??= ShapeSkills();
        return item.Stats.Any(s => s.Id is StatId.SkillOnAttack or StatId.SkillOnHit or StatId.SkillOnKill or StatId.SkillOnGetHit && shapes.Contains(s.Layer >> 6));
    }

    // The skills whose state is another shape that holds back the skills of who is in it (states.txt's disguise and restrict).
    private HashSet<int> ShapeSkills()
    {
        if (_data.GetTable("states") is not { } states || _data.GetTable("skills") is not { } skills
            || states.FindColumn("disguise") is var disguise && disguise < 0 || states.FindColumn("restrict") is var restrict && restrict < 0
            || skills.FindColumn("aurastate") is var state && state < 0 || skills.FindColumn("*Id") is var id && id < 0)
            return [];
        var shapes = Enumerable.Range(0, states.RowCount).Where(r => states.GetInt32(r, disguise) != 0 && states.GetInt32(r, restrict) != 0)
            .Select(r => states.GetString(r, "state")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Enumerable.Range(0, skills.RowCount).Where(r => shapes.Contains(skills.GetString(r, state))).Select(r => skills.GetInt32(r, id))];
    }
}
