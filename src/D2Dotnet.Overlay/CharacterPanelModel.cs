using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

// Stage 68 of the architecture's migration: the typed panel instead of the status's pipe strings ("Level 54 Sorceress · ...",
// "N gold", "stats|...", "res|...", "skill|page|name|level|tree") that GoalHost.Run.cs made and Overlay.cs parsed again.

/// <summary>
/// Their character as the panel shows it: level, class and where the character is, their gold, their four attributes (what gear adds),
/// the points the character has not spent, their resistances and their class's skills with points, by tree.
/// </summary>
public sealed record CharacterPanelModel
{
    /// <summary>Their level.</summary>
    public int Level { get; init; }

    /// <summary>Their class ("Sorceress").</summary>
    public CharacterClass Class { get; init; }

    /// <summary>The area the character is in.</summary>
    public AreaId Area { get; init; }

    /// <summary>The act of <see cref="Area"/>, by the game's levels table, when it has the area.</summary>
    public ActId? Act { get; init; }

    /// <summary>The difficulty of the game the character is in, when it was read.</summary>
    public Difficulty? Difficulty { get; init; }

    /// <summary>Their gold: what the character carries and the stash's.</summary>
    public long Gold { get; init; }

    /// <summary>Strength (gear counted, and without).</summary>
    public StatLine Strength { get; init; }

    /// <summary>Dexterity (gear counted, and without).</summary>
    public StatLine Dexterity { get; init; }

    /// <summary>Vitality (gear counted, and without).</summary>
    public StatLine Vitality { get; init; }

    /// <summary>Energy (gear counted, and without).</summary>
    public StatLine Energy { get; init; }

    /// <summary>Stat points not spent yet.</summary>
    public int UnspentStats { get; init; }

    /// <summary>Skill points not spent yet.</summary>
    public int UnspentSkills { get; init; }

    /// <summary>Their resistances.</summary>
    public Resistances Resists { get; init; }

    /// <summary>Their class's skills with points, by tree, the trees in page order and the highest first in each.</summary>
    public IReadOnlyList<SkillLine> Skills { get; init; } = [];

    /// <summary>
    /// The facts one to a line, as the panel shows them (before the names are spaced out): "Level 54 Sorceress ·
    /// 123,456 gold", then "Nightmare · Act3 · KurastDocks". Short lines, one fact each: the panel is narrow, and one long line was cut off.
    /// </summary>
    public IReadOnlyList<string> Facts =>
    [
        $"Level {Level} {Class} · {Gold:N0} gold",
        $"{(Difficulty is { } d ? $"{d} · " : "")}{(Act is { } a ? $"{a} · " : "")}{(Area == AreaId.None ? "loading" : Area.ToString())}",
    ];

    /// <summary>The four attributes in the character screen's order: Strength, Dexterity, Vitality, Energy.</summary>
    public IReadOnlyList<StatLine> Attributes => [Strength, Dexterity, Vitality, Energy];

    /// <inheritdoc/>
    public bool Equals(CharacterPanelModel? other) =>
        other is not null && Level == other.Level && Class == other.Class && Area == other.Area && Act == other.Act && Difficulty == other.Difficulty
        && Gold == other.Gold && Strength == other.Strength && Dexterity == other.Dexterity && Vitality == other.Vitality
        && Energy == other.Energy && UnspentStats == other.UnspentStats && UnspentSkills == other.UnspentSkills
        && Resists == other.Resists && Skills.SequenceEqual(other.Skills);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Level, Class, Area, Gold, Skills.Count);

    /// <summary>
    /// The panel of <paramref name="me"/>, carrying <paramref name="inventory"/>, in the act <paramref name="act"/>, with
    /// <paramref name="skills"/> (already ordered by tree), in a game of <paramref name="difficulty"/>.
    /// </summary>
    public static CharacterPanelModel Of(MainPlayer me, Inventory inventory, ActId? act, IReadOnlyList<SkillLine> skills, Difficulty? difficulty = null)
    {
        ArgumentNullException.ThrowIfNull(me);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(skills);
        // (The stat itself is before the penalty and the cap: "Fire 145" on Nightmare was the 75 of their character screen.)
        int Resist(StatId stat, StatId cap) => GearValue.ShownResist(me.GetStat(stat) ?? 0, me.GetStat(cap) ?? 0, difficulty ?? D2Dotnet.Difficulty.Normal);
        StatLine Line(StatId stat) => new(me.GetStat(stat) ?? 0, me.BaseStats.GetValue(stat) ?? 0);
        return new CharacterPanelModel
        {
            Level = me.Level,
            Class = me.Class,
            Area = me.Area,
            Act = act,
            Gold = inventory.Gold + inventory.StashGold.Sum(),
            Strength = Line(StatId.Strength),
            Dexterity = Line(StatId.Dexterity),
            Vitality = Line(StatId.Vitality),
            Energy = Line(StatId.Energy),
            UnspentStats = me.GetStat(StatId.StatPoints) ?? 0,
            UnspentSkills = me.GetStat(StatId.SkillPoints) ?? 0,
            Resists = new Resistances(Resist(StatId.FireResist, StatId.MaxFireResist), Resist(StatId.ColdResist, StatId.MaxColdResist),
                Resist(StatId.LightningResist, StatId.MaxLightningResist), Resist(StatId.PoisonResist, StatId.MaxPoisonResist)),
            Difficulty = difficulty,
            Skills = skills,
        };
    }
}

/// <summary>An attribute as the character screen has it: with gear counted, and their own points alone.</summary>
/// <param name="Total">With gear counted.</param>
/// <param name="Base">Their own points.</param>
public readonly record struct StatLine(int Total, int Base)
{
    /// <summary>What gear adds (0 when nothing).</summary>
    public int Added => Math.Max(0, Total - Base);
}

/// <summary>Their resistances as their character screen has them, in percent (below 0 on Nightmare and Hell when too low).</summary>
public readonly record struct Resistances(int Fire, int Cold, int Lightning, int Poison);

/// <summary>A skill with points on the skill card.</summary>
/// <param name="Page">Its tree: skilldesc.txt's <c>SkillPage</c>, 1 to 3.</param>
/// <param name="Skill">The skill.</param>
/// <param name="Level">The points spent on it.</param>
/// <param name="Tree">The tree's name in the game's tables (charstats' <c>StrSkillTab</c>), or empty when it has none.</param>
/// <param name="Added">What items (and a shrine) add to the points spent.</param>
public readonly record struct SkillLine(int Page, SkillId Skill, int Level, string Tree, int Added = 0)
{
    /// <summary>The level it works at: the points spent and what items add.</summary>
    public int Total => Level + Added;
}
