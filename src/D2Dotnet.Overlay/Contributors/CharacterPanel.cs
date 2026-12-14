using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

// Moved at stage 68 of docs/architecture.md: the status GoalHost.Run.cs made (Overlay.Status, read once a second by
// Overlay.StatusLines), the life and mana (Overlay.Vitals), the step and why (Bot.Step and Bot.Why, the reporter's) and
// the quest (Overlay.Quest, set by the SampleBot's goal runner; now its ActivityStarted event).

/// <summary>
/// The panel at the top left: the quest she is on, what she does and why, her life and mana, and her character (level,
/// area, gold, attributes, unspent points, resistances; her skills on the card at the top right), read once a second.
/// </summary>
public sealed class CharacterPanel : IOverlayContributor, IDisposable
{
    private readonly GameDatabase? _data;
    private readonly IActivityReporter _reporter;
    private readonly Func<Difficulty?>? _difficulty;
    private readonly IDisposable _subscription;
    private readonly Throttled<CharacterPanelModel?> _character = new(TimeSpan.FromSeconds(1), null);
    private readonly IDisposable _rewardsTold;
    private volatile string _quest = "";
    private volatile string _rewards = "";

    /// <summary>
    /// The panel of the activities <paramref name="events"/> announce, the step <paramref name="reporter"/> reports, and
    /// her character, whose act, skills' trees and their names <paramref name="data"/> gives (none without), in a game of the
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

    /// <summary>The quest (or errand) she is on, as the last <see cref="ActivityStarted"/> named it.</summary>
    public string Quest => _quest;

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scene = context.Scene;
        scene.Quest = _quest;
        scene.Menus = context.State.Menus;
        var me = context.Player;
        scene.Step = OverlayText.Now(_reporter.Step, context.State.Menus, dead: me?.GetStat(StatId.Life) is <= 0);
        scene.Why = _reporter.Why;
        scene.Rewards = _rewards;
        scene.Vitals = me is null ? null : new OverlayVitals(me.LifePercent ?? 0, me.ManaPercent ?? 0);
        // (While an area loads the level read is still the one left: the line without it, until she is there.)
        var loading = context.State.Menus.LoadingScreen;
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
    /// The class's own skills with points, by skill tree (skilldesc SkillPage), the trees in order and the highest first in
    /// each. (Stage 42 of docs/architecture.md: the tree's name the game's for every class, charstats' StrSkillTab of the
    /// page: "Fire", "Poison and Bone", "Offensive Auras".)
    /// </summary>
    public IReadOnlyList<SkillLine> Skills(MainPlayer me)
    {
        ArgumentNullException.ThrowIfNull(me);
        if (_data is not { } data)
            return [];
        return me.Skills.Where(k => k.Value.Level > 0)
            .Select(k => (Skill: k.Key, k.Value.Level, Info: data.Skills.Find(k.Key)))
            .Where(k => k.Info is { CharacterClass.Length: > 0 } && data.SkillDescriptions.Find(k.Info.Description) is { Page: > 0 })
            .Select(k => (k.Skill, k.Level, Page: data.SkillDescriptions.Find(k.Info!.Description)!.Page))
            .OrderBy(k => k.Page).ThenByDescending(k => k.Level).ThenBy(k => k.Skill.ToString())
            .Select(k => new SkillLine(k.Page, k.Skill, k.Level, data.Localization.GetSkillTreeName(me.Class, k.Page) ?? ""))
            .ToList();
    }

    /// <summary>Stops listening for the activities.</summary>
    public void Dispose()
    {
        _subscription.Dispose();
        _rewardsTold.Dispose();
    }
}
