using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Where a class spends its points: stats by targets, skills by a plan of (skill, level) steps taken in order. A step
/// whose skill needs a level the character does not have yet waits; one whose skill needs other skills first spends
/// on those (skills.txt <c>reqskill</c>), so the plan only names the skills it wants.
/// </summary>
internal sealed record CharacterBuild(
    IReadOnlyList<(StatId Stat, int UpTo)> Stats,
    StatId RestOfTheStats,
    IReadOnlyList<(SkillId Skill, int Level)> Skills,
    Func<Bot, MainPlayer, int>? StrengthGoal = null)
{
    /// <summary>The builds per class; the other classes come when they are played.</summary>
    public static IReadOnlyDictionary<CharacterClass, CharacterBuild> ByClass { get; } = new Dictionary<CharacterClass, CharacterBuild>
    {
        // A Fire Ball Sorceress with Teleport, as the guides have it (read 2026-12-10: Icy Veins' Fireball Sorceress, its
        // stats table "Strength: enough for gear, Dexterity: enough for gear, Vitality: everything else, Energy: none";
        // Maxroll's Meteor Sorceress, "enough Stat Points into Strength to equip your gear", the rest into Vitality).
        // Strength follows the gear (see CharacterBuild.StrengthFor); no Energy (mana from gear, Warmth, potions).
        // Skills: one point each in Warmth, Frozen Armor, Teleport (Telekinesis before it) and Static Field (a quarter
        // of a boss's life a cast); then Fire Ball, Meteor and Fire Bolt to 20 (Fire Ball gains 14% fire damage per level
        // of Fire Bolt and of Meteor: more than Fire Mastery's), Fire Mastery last. The skills each needs first (Inferno,
        // Blaze, Fire Wall for Meteor; Charged Bolt for Static Field) get their point on the way.
        [CharacterClass.Sorceress] = new(
            Stats: [(StatId.Strength, 35)],
            RestOfTheStats: StatId.Vitality,
            StrengthGoal: SorceressStrength,
            Skills:
            [
                (SkillId.FireBolt, 4), (SkillId.Warmth, 1), (SkillId.FrozenArmor, 1), (SkillId.FireBolt, 7),
                (SkillId.FireBall, 1), (SkillId.FireBall, 8),
                (SkillId.Teleport, 1), (SkillId.StaticField, 1), (SkillId.Meteor, 1), (SkillId.FireMastery, 1),
                (SkillId.FireBall, 20), (SkillId.Meteor, 20), (SkillId.FireBolt, 20), (SkillId.FireMastery, 20),
            ]),
    };

    /// <summary>
    /// The Strength a Sorceress's gear asks at her stage of the game. The guides' end is 156, a Spirit Monarch's (Icy
    /// Veins' Sorceress pages: "enough for gear", the Monarch the most of it); before that what the shields and armour
    /// of the difficulty ask: Normal's light ones (a Large Shield 34, Light Plate 41), Nightmare's exceptional ones (a
    /// Grim Shield 58, a Mage Plate 55, a Spirit in a Kite Shield's 47 or a Crown Shield's 89 at most), and Hell's elite,
    /// from the Monarch's level (54) on. Rising with her level inside each, so a few points go there every level.
    /// </summary>
    private static int SorceressStrength(Bot bot, MainPlayer player)
    {
        var (from, to, fromLevel, toLevel) = bot.Act.Difficulty switch
        {
            Difficulty.Normal => (35, 50, 15, 40),
            Difficulty.Nightmare => (50, 90, 40, 65),
            _ => (90, 156, 65, 80),
        };
        var share = Math.Clamp((player.Level - fromLevel) / (double)(toLevel - fromLevel), 0, 1);
        return (int)Math.Round(from + (to - from) * share);
    }

    /// <summary>Spends every unspent stat and skill point by the build of the player's class.</summary>
    public static void SpendPoints(Bot bot, GameUi ui)
    {
        var player = bot.Player();
        if (!ByClass.TryGetValue(player.Class, out var build))
            return;
        if ((player.GetStat(StatId.StatPoints) ?? 0) == 0 && (player.GetStat(StatId.SkillPoints) ?? 0) == 0)
            return;

        try
        {
            while ((bot.Player().GetStat(StatId.StatPoints) ?? 0) > 0)
            {
                if (!ui.SpendStatPoint(build.NextStat(bot, bot.Player())))
                    break;
            }

            while ((bot.Player().GetStat(StatId.SkillPoints) ?? 0) > 0)
            {
                if (build.NextSkill(bot, bot.Player()) is not { } skill || !ui.SpendSkillPoint(skill))
                    break;
            }
        }
        finally
        {
            ui.ClosePanels();
        }
    }

    private StatId NextStat(Bot bot, MainPlayer player)
    {
        foreach (var (stat, upTo) in Stats)
        {
            var target = stat == StatId.Strength ? Math.Max(upTo, StrengthFor(bot, player)) : upTo;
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
    /// could not wear for Strength alone asked for (<see cref="D2Dotnet.Automation.Items.GearStrengthGoal.StrengthWanted"/>), at most 156 (a Monarch,
    /// for Spirit: the most a guide asks of her).
    /// </summary>
    public static int StrengthFor(Bot bot, MainPlayer player) =>
        Math.Min(156, Math.Max(bot.Items.StrengthWanted,
            bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).Select(i => i.Info?.RequiredStrength ?? 0).DefaultIfEmpty(0).Max()));

    // The first plan step not reached yet that can take a point now (or a skill it needs first).
    private SkillId? NextSkill(Bot bot, MainPlayer player)
    {
        foreach (var (skill, level) in Skills)
        {
            if (Level(player, skill) >= level)
                continue;
            if (Spendable(bot, player, skill) is { } now)
                return now;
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
