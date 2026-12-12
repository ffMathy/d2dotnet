using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

// Stage 40 of docs/architecture.md: the tables are the profile's (Profiles.FireSorceress.Plan, copied from here with
// their comments; SorceressProfileTests hold them equal). This record is the plan's runtime until the build moves
// (IBuildStrategy, PointSpender): ByClass is built from the built-in profiles, SpendPoints reads the game scope's profile.

/// <summary>
/// Where a class spends its points: stats by targets, skills by a plan of (skill, level) steps taken in order. A step
/// whose skill needs a level the character does not have yet waits; one whose skill needs other skills first spends
/// on those (skills.txt <c>reqskill</c>), so the plan only names the skills it wants.
/// </summary>
internal sealed record CharacterBuild(
    IReadOnlyList<(StatId Stat, int UpTo)> Stats,
    StatId RestOfTheStats,
    IReadOnlyList<(SkillId Skill, int Level)> Skills,
    Func<Bot, MainPlayer, int>? StrengthGoal = null,
    int GearStrengthCap = 156)
{
    // (Stage 44 of docs/architecture.md: the Hammerdin's level a stat target starts at, and the skill steps the points are
    // saved for; none for the Fire Sorceress, whose spending is unchanged.)

    /// <summary>The level each stat target of <see cref="Stats"/> starts at (none: level 1 for every one).</summary>
    public IReadOnlyList<int> StatsFromLevel { get; init; } = [];

    /// <summary>Whether the points wait for each step of <see cref="Skills"/> while it cannot take one (none: no step waits).</summary>
    public IReadOnlyList<bool> SavePoints { get; init; } = [];

    /// <summary>The builds per class: those of the built-in profiles with a plan.</summary>
    public static IReadOnlyDictionary<CharacterClass, CharacterBuild> ByClass { get; } =
        D2Dotnet.Automation.Characters.Profiles.Builtin.Values.Where(p => p.Plan is not null).ToDictionary(p => p.Class, p => From(p.Plan!));

    /// <summary>The runtime of a profile's plan: its Strength goal by the difficulty played and her level.</summary>
    public static CharacterBuild From(D2Dotnet.Automation.Characters.BuildPlan plan) => new(
        [.. plan.Stats.Select(s => (s.Stat, s.UpTo))],
        plan.RestOfTheStats,
        [.. plan.Skills.Select(s => (s.Skill, s.Level))],
        plan.StrengthGoal.Count == 0 ? null : (bot, player) => plan.StrengthGoalAt(bot.Act.Difficulty, player.Level)!.Value,
        plan.GearStrengthCap)
    {
        StatsFromLevel = [.. plan.Stats.Select(s => s.FromLevel)],
        SavePoints = [.. plan.Skills.Select(s => s.SavePoints)],
    };

    /// <summary>Spends every unspent stat and skill point by the build of the player's class.</summary>
    public static async Task SpendPointsAsync(Bot bot, GameUi ui, CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        // (Stage 40: the plan of the profile she plays with in this game.)
        if (bot.Profile.Plan is not { } plan)
            return;
        // (Stage 44: the plan after the respec once it was used, the Hammerdin's hammers.)
        var build = From(plan.Current(bot.Act.Difficulty, BotStores.QuestProgress.RespecUsed));
        if ((player.GetStat(StatId.StatPoints) ?? 0) == 0 && (player.GetStat(StatId.SkillPoints) ?? 0) == 0)
            return;

        try
        {
            while ((bot.Player().GetStat(StatId.StatPoints) ?? 0) > 0)
            {
                if (!await ui.SpendStatPointAsync(build.NextStat(bot, bot.Player()), cancellationToken: cancellationToken))
                    break;
            }

            while ((bot.Player().GetStat(StatId.SkillPoints) ?? 0) > 0)
            {
                if (build.NextSkill(bot, bot.Player()) is not { } skill || !await ui.SpendSkillPointAsync(skill, cancellationToken: cancellationToken))
                    break;
            }
        }
        finally
        {
            await ui.ClosePanelsAsync(cancellationToken: cancellationToken);
        }
    }

    private StatId NextStat(Bot bot, MainPlayer player)
    {
        for (var i = 0; i < Stats.Count; i++)
        {
            var (stat, upTo) = Stats[i];
            if (i < StatsFromLevel.Count && player.Level < StatsFromLevel[i])
                continue;
            var target = stat == StatId.Strength ? Math.Max(upTo, StrengthFor(bot, player, GearStrengthCap)) : upTo;
            if ((player.BaseStats.GetValue(stat) ?? 0) < target)
                return stat;
        }

        // Towards the Strength her gear of this stage of the game asks (in all, gear counted), one point there for each
        // in the rest (Vitality) while below it.
        if (StrengthGoal?.Invoke(bot, player) is { } goal && (player.GetStat(StatId.Strength) ?? 0) < goal
            && (player.BaseStats.GetValue(StatId.Strength) ?? 0) <= (player.BaseStats.GetValue(RestOfTheStats) ?? 0))
            return StatId.Strength;

        return RestOfTheStats;
    }

    /// <summary>
    /// The Strength her gear asks for ("enough for gear"): the most any worn item needs, and what a clear upgrade she
    /// could not wear for Strength alone asked for (<see cref="D2Dotnet.Automation.Items.GearStrengthGoal.StrengthWanted"/>), at most
    /// <paramref name="cap"/> (156 for her: a Monarch, for Spirit, the most a guide asks of her).
    /// </summary>
    public static int StrengthFor(Bot bot, MainPlayer player, int cap = 156) =>
        Math.Min(cap, Math.Max(bot.Items.StrengthWanted,
            bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).Select(i => i.Info?.RequiredStrength ?? 0).DefaultIfEmpty(0).Max()));

    // The first plan step not reached yet that can take a point now (or a skill it needs first).
    private SkillId? NextSkill(Bot bot, MainPlayer player)
    {
        for (var i = 0; i < Skills.Count; i++)
        {
            var (skill, level) = Skills[i];
            if (Level(player, skill) >= level)
                continue;
            if (Spendable(bot, player, skill) is { } now)
                return now;
            // (A step the points are saved for: none spent past it until it can take them.)
            if (i < SavePoints.Count && SavePoints[i])
                return null;
        }

        return null;
    }

    // The skill itself when a point can go into it now, else the first skill it needs that can; null when none can.
    private static SkillId? Spendable(Bot bot, MainPlayer player, SkillId skill, int depth = 0)
    {
        if (depth > 5 || bot.Data.Skills.Find(skill) is not { } info || player.Level < info.RequiredLevel)
            return null;
        foreach (var required in info.RequiredSkills)
        {
            if (Level(player, required) < 1)
                return Spendable(bot, player, required, depth + 1);
        }

        return skill;
    }

    // Hard points: a skill the character has at 0 points reads 0 (a new Sorceress's Fire Bolt).
    private static int Level(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
}
