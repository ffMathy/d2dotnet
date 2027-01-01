using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Build;

// Stage 69 (step 17) of the architecture's migration (.claude/rules/projects-and-layers.md): the SampleBot's CharacterBuild.SpendPointsAsync, NextStat,
// StrengthFor, NextSkill and Spendable (CharacterBuild.cs), moved verbatim. The bot they took is the library's roles: their
// read at a safe point, the act's map (the difficulty), the profile the character plays with, the gear's wish for Strength, the
// equipped items over the reader, the skill table and whether Akara's respec was used. The panels' clicks are the caller's
// (each made its own GameUi, as the bot's callers did).

/// <summary>
/// Spends their stat and skill points by the plan of the profile the character plays with (<see cref="CharacterBuild"/>): stats by
/// targets, the Strength their gear asks for, then the rest; skills by the plan's steps in order, each skill's
/// prerequisites first.
/// </summary>
public sealed partial class PointSpender : IPointSpender
{
    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _items;
    private readonly QuestProgress _progress;
    private readonly Func<CharacterProfile> _profile;
    private readonly GameUi _ui;

    /// <summary>Points spent through <paramref name="ui"/>'s panels.</summary>
    /// <param name="reader">What the character wears (no safe point).</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="act">The act's map: the difficulty played.</param>
    /// <param name="data">The skills: the level each needs and the skills it needs first.</param>
    /// <param name="items">The Strength a clear upgrade the character could not wear asked for.</param>
    /// <param name="progress">Whether Akara's respec was used (the plan after it, then).</param>
    /// <param name="profile">The profile the character plays with.</param>
    /// <param name="ui">The character screen's and the skill tree's clicks.</param>
    public PointSpender(GameReader reader, HeartbeatPlayer player, IActMap act, GameDatabase data, GearEvaluator items,
        QuestProgress progress, Func<CharacterProfile> profile, GameUi ui)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(ui);
        (_reader, _player, _act, _data, _items, _progress, _profile, _ui) = (reader, player, act, data, items, progress, profile, ui);
    }

    /// <summary>
    /// The outfits of what the character has: one that waits for a few points gets them before anything else, when it is worth more than
    /// they would be in Vitality. Null: none is asked about.
    /// </summary>
    // (The guides: "enough into Strength and Dexterity to equip your gear", the rest Vitality: Maxroll's Blizzard Sorceress and
    // Gamer Guides' "Stat Points", read 2026-12-14.)
    public IOutfits? Outfits { get; init; }

    /// <summary>Told what points are spent on gear.</summary>
    public ILogger<PointSpender>? Logger { get; init; }

    /// <summary>
    /// Binds a skill just learned to a key: keys were bound on entering a game only, so a first point spent in the middle of one
    /// was not cast until the next. Null: none is bound here.
    /// </summary>
    public SkillKeyBinder? Keys { get; init; }

    /// <summary>Spends every unspent stat and skill point by the build of the player's class.</summary>
    public async Task SpendPointsAsync(CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        // (Stage 40: the plan of the profile the character plays with in this game.)
        if (_profile().Plan is not { } plan)
            return;
        // (Stage 44: the plan after the respec once it was used, the Hammerdin's hammers.)
        var build = CharacterBuild.From(plan.Current(_act.Act.Difficulty, d => _progress.RespecUsed(player.Name, d) || plan.IsPastRespec(player)));
        if ((player.GetStat(StatId.StatPoints) ?? 0) == 0 && (player.GetStat(StatId.SkillPoints) ?? 0) == 0)
            return;

        var known = _player.Player().Skills;
        try
        {
            // (The skills first: the weapon their attack asks for is known only once it has its points. After a reset the gear was chosen with
            // none learned, and an Amazon of javelin skills got the Strength for a sword, run4154 08:36:50, 26 December 2026.)
            while ((_player.Player().GetStat(StatId.SkillPoints) ?? 0) > 0)
            {
                if (NextSkill(build, _player.Player()) is not { } skill || !await _ui.SpendSkillPointAsync(skill, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
            }

            // (Asked once: what waits is the same for all the points of a visit.)
            (int Strength, int Dexterity)? gear = null;
            while ((_player.Player().GetStat(StatId.StatPoints) ?? 0) > 0)
            {
                var them = _player.Player();
                if (gear is null && !PlanFirst(build, them))
                    gear = GearGoal(them);
                if (!await _ui.SpendStatPointAsync(NextStat(build, them, gear ?? default), cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
            }
        }
        finally
        {
            await _ui.ClosePanelsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (Keys is { } keys && _player.Player().Skills.Any(s => s.Value.Learned > 0 && !(known.TryGetValue(s.Key, out var before) && before.Learned > 0)))
            await keys.BindAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The stat <paramref name="build"/> puts <paramref name="player"/>'s next point in.</summary>
    public StatId NextStat(CharacterBuild build, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(player);
        return NextStat(build, player, GearGoal(player));
    }

    // After a reset the plan's own targets come before what more the gear asks: among so many points to spend every outfit looks cheap.
    internal bool PlanFirst(CharacterBuild build, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(build);
        return OutfitPlanner.AfterReset(player) && NextStat(build, player, default) != build.RestOfTheStats;
    }

    // The Strength and Dexterity of their own that the outfit waiting asks; none waiting: none.
    private (int Strength, int Dexterity) GearGoal(MainPlayer player)
    {
        if (Outfits?.Waiting() is not { } waiting)
            return default;
        if ((player.GetStat(StatId.StatPoints) ?? 0) > 0)
            Log(Logger ?? (ILogger)NullLogger.Instance, $"{waiting.Lacks} short of {waiting.For} (the outfit {waiting.Gain:+0;-0}: {waiting.Why}): the next points go there.");
        return ((player.BaseStats.GetValue(StatId.Strength) ?? 0) + waiting.Strength, (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) + waiting.Dexterity);
    }

    // (The build's own plan, with the points a waiting outfit asks for given: none of them, the plan alone.)
    internal StatId NextStat(CharacterBuild build, MainPlayer player, (int Strength, int Dexterity) gear)
    {
        if ((player.BaseStats.GetValue(StatId.Strength) ?? 0) < gear.Strength)
            return StatId.Strength;
        if ((player.BaseStats.GetValue(StatId.Dexterity) ?? 0) < gear.Dexterity)
            return StatId.Dexterity;
        for (var i = 0; i < build.Stats.Count; i++)
        {
            var (stat, upTo) = build.Stats[i];
            if (i < build.StatsFromLevel.Count && player.Level < build.StatsFromLevel[i])
                continue;
            if ((player.BaseStats.GetValue(stat) ?? 0) < upTo)
                return stat;
            // (The game checks an item's Strength against their whole Strength, gear counted: points of their own only for what
            // the gear does not give. Before, the worn items' needs were held against their own Strength alone: 142 of their
            // own and 24 from gear at level 79, 166, ten past even a Spirit Monarch's 156. The guides: Gamer Guides' "Stat
            // Points" and Spirit pages, icy-veins' Sorceress gear pages, read 2026-12-16: 156 for the Monarch, gear counted.)
            if (stat == StatId.Strength && (player.GetStat(StatId.Strength) ?? 0) < StrengthFor(build.GearStrengthCap))
                return stat;
        }

        // Towards the Strength their gear of this stage of the game asks (in all, gear counted), one point there for each
        // in the rest (Vitality) while below it.
        if (build.StrengthGoal?.Invoke(_act.Act.Difficulty, player.Level) is { } goal && (player.GetStat(StatId.Strength) ?? 0) < goal
            && (player.BaseStats.GetValue(StatId.Strength) ?? 0) <= (player.BaseStats.GetValue(build.RestOfTheStats) ?? 0))
            return StatId.Strength;

        // Towards three blows in four blocked, with a shield on, one point there for each in the rest at the most.
        if (_act.Act.Difficulty >= build.FullBlockFrom && Blocking.ChanceOf(_data, player) < Blocking.Most && player.GetStat(StatId.ChanceToBlock) is > 0
            && (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) <= (player.BaseStats.GetValue(build.RestOfTheStats) ?? 0))
            return StatId.Dexterity;

        return build.RestOfTheStats;
    }

    /// <summary>
    /// The Strength their gear asks for ("enough for gear"): the most any worn item needs, and what a clear upgrade the character
    /// could not wear for Strength alone asked for (<see cref="GearStrengthGoal.StrengthWanted"/>), at most
    /// <paramref name="cap"/> (156 for them: a Monarch, for Spirit, the most a guide asks of them).
    /// </summary>
    public int StrengthFor(int cap = 156) =>
        Math.Min(cap, Math.Max(_items.StrengthWanted,
            _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).Select(GearEvaluator.RequiredStrength).DefaultIfEmpty(0).Max()));

    // The first plan step not reached yet that can take a point now (or a skill it needs first).
    /// <summary>The skill <paramref name="build"/> puts <paramref name="player"/>'s next point in, or null when none can take it now.</summary>
    public SkillId? NextSkill(CharacterBuild build, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(player);
        for (var i = 0; i < build.Skills.Count; i++)
        {
            var (skill, level) = build.Skills[i];
            if (Level(player, skill) >= level)
                continue;
            if (Spendable(player, skill) is { } now)
                return now;
            // A skill the character has that its level holds back (a point a level from its required one) passes the point on to the
            // next step: each level gives one point and lets it take one more, so a point kept for it waits until it is
            // full, never used before. (Sereth, a Bow Amazon of 24, kept three quests' points for Exploding Arrow at 13 and
            // fought Diablo's Infector of Souls with Fire Arrow at 4, its next step, run3762, 21 December 2026.)
            // (A step the points are saved for: none spent past it until it can take them.)
            if (i < build.SavePoints.Count && build.SavePoints[i])
                return null;
        }

        return null;
    }

    // The skill itself when a point can go into it now, else the first skill it needs that can; null when none can.
    private SkillId? Spendable(MainPlayer player, SkillId skill, int depth = 0)
    {
        // A skill takes a point a level from its required one: its next point needs their level at least that plus the points
        // it has. (A Warlock of level 18 tried 53 times in one run to put an eighth point into Miasma Chains, required
        // level 12, and the game refused every one, run3629, 19 December 2026.)
        if (depth > 5 || _data.Skills.Find(skill) is not { } info || player.Level < info.RequiredLevel + Level(player, skill))
            return null;
        foreach (var required in info.RequiredSkills)
        {
            if (Level(player, required) < 1)
                return Spendable(player, required, depth + 1);
        }

        return skill;
    }

    // Hard points: a skill the character has at 0 points reads 0 (a new Sorceress's Fire Bolt).
    private static int Level(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var p) ? p.Learned : 0;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
