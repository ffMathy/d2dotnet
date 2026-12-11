using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Activities;

// Stage 54 of docs/architecture.md: the SampleBot's RespecQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (Shop.ChooseOptionByKeys, bot.Input.PressKey,
// CloseDialog and Failure the seam's), the static BotStores.QuestProgress the IQuestProgressStore given, DateTime the
// services' clock. Interop.VkReturn is the library's VirtualKeys.Return.

/// <summary>
/// The Den of Evil's reward used once: Akara resets every stat and skill point, and the build spends them again (a
/// Sorceress built before Energy was in her build: 93 mana at level 30). Marked on disk once tried, never repeated.
/// </summary>
public sealed class RespecActivity : QuestActivity
{
    private readonly ILegacyActQuests _acts;
    private readonly IQuestProgressStore _progress;

    /// <summary>The respec through <paramref name="services"/> and <paramref name="acts"/>, its use kept in <paramref name="progress"/>.</summary>
    public RespecActivity(QuestServices services, ILegacyActQuests acts, IQuestProgressStore progress)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(progress);
        (_acts, _progress) = (acts, progress);
    }

    /// <inheritdoc/>
    public override string Title => "Respec at Akara";

    // One per difficulty (Akara's reset after the Den of Evil is the difficulty's own). Normal's was used.
    // (respec-used[-<difficulty>].txt, BotStores.QuestProgress.)
    private bool Used() => _progress.RespecUsed(_acts.Difficulty);

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act1DenOfEvil;

    // Stage 42 of docs/architecture.md: the gate is her profile's RespecTrigger (the Fire Sorceress's: the Den of Evil's
    // reward, Energy above 45), not a Sorceress's Energy alone; a build without one never respecs, as no other class did.
    // (Only the Den of Evil's reward is taken here: Akara's reset is the only one this quest knows.)
    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Used() || Services.Bot.Player() is not { } player
        || !Wanted(_acts.Profile, player, _acts.Difficulty, reward => Services.Bot.QuestState(reward).IsCompleted());

    /// <summary>
    /// True when her build asks for the reset now: its trigger is the Den of Evil's reward, its rules hold on
    /// <paramref name="difficulty"/> (the points it no longer spends past the trigger's mark; stage 44: her level reached,
    /// the difficulty the one asked, the Hammerdin's 19 in Normal), and the reward's quest is completed (asked last, as before).
    /// </summary>
    public static bool Wanted(CharacterProfile profile, MainPlayer player, Difficulty difficulty, Func<QuestId, bool> completed)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(completed);
        return profile.Plan?.Respec is { Reward: QuestId.Act1DenOfEvil } respec
               // Points the build no longer spends: Energy past a Sorceress's 35 (the guides put none there; 80 went in before).
               && respec.Holds(player, difficulty)
               && completed(respec.Reward);
    }

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        var time = Services.Clock.Time;
        q.Log($"Respec: her points again by the build (energy {bot.Player().BaseStats.GetValue(StatId.Energy)}, mana {bot.Player().GetStat(StatId.MaxMana)}).");
        await bot.TravelToAsync(AreaId.RogueEncampment, cancellationToken: cancellationToken).ConfigureAwait(false);
        var before = bot.Player().GetStat(StatId.StatPoints) ?? 0;
        var nextEnter = time.GetUtcNow().AddSeconds(1);
        bool Reset()
        {
            if ((bot.Player().GetStat(StatId.StatPoints) ?? 0) > before + 20)
                return true;
            // The confirmation: a second NPC menu, "Reset Stat/Skill Points", OK highlighted (an Enter only with no
            // menu open never pressed it).
            if (time.GetUtcNow() >= nextEnter)
            {
                _acts.PressKey(VirtualKeys.Return);
                nextEnter = time.GetUtcNow().AddSeconds(1);
            }

            return false;
        }

        // Talk, Trade, Reset Stat/Skill Points (seen in the game).
        var done = await _acts.ChooseOptionByKeysAsync(MonsterId.Akara, Reset, settle: 5, option: 2, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _acts.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _progress.MarkRespecUsed(_acts.Difficulty, $"{time.GetLocalNow():yyyy-MM-dd HH:mm:ss} {(done ? "reset" : "not reset")}");
        if (!done)
        {
            _acts.Failure("Akara's respec did not reset the points.");
            return;
        }

        q.Log($"Respec: {bot.Player().GetStat(StatId.StatPoints)} stat and {bot.Player().GetStat(StatId.SkillPoints)} skill points to spend again.");
        bot.Proof("respec");
    }
}
