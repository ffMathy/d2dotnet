using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

// Moved at stage 68 of the architecture's migration: the status GoalHost.Run.cs made (Overlay.Status, read once a second by
// Overlay.StatusLines), the life and mana (Overlay.Vitals), the step and why (Bot.Step and Bot.Why, the reporter's) and
// the quest (Overlay.Quest, set by the SampleBot's goal runner; now its ActivityStarted event).

/// <summary>
/// The panel at the top left: the quest the character is on, what the character does and why, their life and mana, and their character (level,
/// area, gold, attributes, unspent points, resistances; their skills on the card at the top right), read once a second.
/// </summary>
public sealed class CharacterPanel : IOverlayContributor, IDisposable
{
    private readonly GameDatabase? _data;
    private readonly IActivityReporter _reporter;
    private readonly Func<Difficulty?>? _difficulty;
    private readonly IDisposable _subscription;
    private readonly Throttled<CharacterPanelModel?> _character = new(TimeSpan.FromSeconds(1), null);
    private readonly IDisposable _rewardsTold;
    private readonly LoadWatch _loads = new();
    private volatile string _quest = "";
    private volatile string _rewards = "";

    /// <summary>
    /// The panel of the activities <paramref name="events"/> announce, the step <paramref name="reporter"/> reports, and
    /// their character, whose act, skills' trees and their names <paramref name="data"/> gives (none without), in a game of the
    /// difficulty <paramref name="difficulty"/> reads.
    /// </summary>
    public CharacterPanel(IActivityReporter reporter, IAutomationEvents events, GameDatabase? data = null, Func<Difficulty?>? difficulty = null)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(events);
        (_reporter, _data, _difficulty) = (reporter, data, difficulty);
        _subscription = events.Subscribe<ActivityStarted>(e => _quest = e.Title);
        _rewardsTold = events.Subscribe<RewardsWaiting>(e => _rewards = e.Rewards.Count == 0 ? "" : "Rewards waiting: " + string.Join(", ", e.Rewards));
    }

    /// <summary>The quest (or errand) the character is on, as the last <see cref="ActivityStarted"/> named it.</summary>
    public string Quest => _quest;

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scene = context.Scene;
        scene.Quest = _quest;
        scene.Menus = context.State.Menus;
        // (The game shows a portrait for their mercenary and one for each kind of their summons, while they live.)
        scene.Companions = context.State.Monsters.Where(m => (m.IsMercenary || m.IsPet) && m.GetStat(StatId.Life) > 0)
            .Select(m => m.IsMercenary ? MonsterId.Guard : m.Class).Distinct().Count();
        var me = context.Player;
        var loading = _loads.IsLoading(context.State.Menus.LoadingScreen, me?.Position, context.Now);
        scene.Step = OverlayText.Now(_reporter.Step, context.State.Menus, loading, dead: me?.GetStat(StatId.Life) is <= 0);
        scene.Why = _reporter.Why;
        scene.Tasks = _reporter.Reasons;
        scene.Rewards = _rewards;
        scene.Vitals = me is null ? null : new OverlayVitals(me.LifePercent ?? 0, me.ManaPercent ?? 0);
        // (While an area loads the level read is still the one left: the line without it, until the character is there.)
        var character = _character.Get(context.Now, last =>
        {
            try
            {
                return me is null ? null : CharacterPanelModel.Of(me, context.State.Inventory, _data?.Levels.Find(me.Area)?.Act, Skills(me), _difficulty?.Invoke());
            }
            catch (Exception error) when (error is not AutomationInterruptedException)
            {
                // (A read while the game loads; the last panel stays.)
                return last;
            }
        });
        scene.Character = loading && character is not null ? character with { Area = AreaId.None, Act = null } : character;
    }

    /// <summary>
    /// The skills the character has, each with the points spent and what items add (<see cref="SkillLevels"/>), by skill tree
    /// (skilldesc SkillPage), the trees in order and the highest first in each. (Stage 42 of the architecture's migration: the tree's name the game's for every class, charstats' StrSkillTab of the
    /// page: "Fire", "Poison and Bone", "Offensive Auras".)
    /// </summary>
    public IReadOnlyList<SkillLine> Skills(MainPlayer me)
    {
        ArgumentNullException.ThrowIfNull(me);
        if (_data is not { } data)
            return [];
        // (One no point is spent on counts when an item gives it: Enigma's Teleport, under a heading of its own for another class's.)
        return me.Skills.Keys.Concat(me.Stats.Where(s => s.Id == StatId.NonClassSkill).Select(s => (SkillId)s.Layer)).Distinct()
            .Select(k => (Skill: k, Level: me.Skills.TryGetValue(k, out var points) ? points.Learned : 0, Total: SkillLevels.Total(data, me, k), Info: data.Skills.Find(k)))
            .Where(k => k.Total > 0 && k.Info is { CharacterClass.Length: > 0 } && data.SkillDescriptions.Find(k.Info.Description) is { Page: > 0 })
            .Select(k => (k.Skill, k.Level, k.Total, Page: IsOf(me.Class, k.Info!) ? data.SkillDescriptions.Find(k.Info!.Description)!.Page : FromItems))
            .OrderBy(k => k.Page).ThenByDescending(k => k.Total).ThenBy(k => k.Skill.ToString())
            .Select(k => new SkillLine(k.Page, k.Skill, k.Level, k.Page == FromItems ? "From items" : data.Localization.GetSkillTreeName(me.Class, k.Page) ?? "", k.Total - k.Level))
            .ToList();
    }

    // After the class's three trees.
    private const int FromItems = 4;

    private static bool IsOf(CharacterClass characterClass, SkillInfo skill) => characterClass.ToString().StartsWith(skill.CharacterClass, StringComparison.OrdinalIgnoreCase);

    /// <summary>Stops listening for the activities.</summary>
    public void Dispose()
    {
        _subscription.Dispose();
        _rewardsTold.Dispose();
    }
}
