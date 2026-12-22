using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Activities;

// Stage 54 of the architecture's migration: the SampleBot's RespecQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (Shop.ChooseOptionByKeys, bot.Input.PressKey,
// CloseDialog and Failure), the static BotStores.QuestProgress the IQuestProgressStore given, DateTime the
// services' clock. Interop.VkReturn is the library's VirtualKeys.Return.

/// <summary>
/// The Den of Evil's reward used once: Akara resets every stat and skill point, and the build spends them again (a
/// Sorceress built before Energy was in their build: 93 mana at level 30). Marked on disk once tried, never repeated.
/// </summary>
public sealed class RespecActivity : QuestActivity
{
    private readonly IQuestProgressStore _progress;

    /// <summary>The respec through <paramref name="services"/>, its use kept in <paramref name="progress"/>.</summary>
    public RespecActivity(QuestServices services, IQuestProgressStore progress)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _progress = progress;
    }

    /// <inheritdoc/>
    public override string Title => "Respec at Akara";

    // One per difficulty (Akara's reset after the Den of Evil is the difficulty's own). Normal's was used.
    // (respec-used[-<difficulty>].txt, BotStores.QuestProgress.)
    // Per character when the store keeps it so (ICharacterRespecs): another character's reset is not theirs.
    private bool Used() => _progress is ICharacterRespecs mine && Services.Player() is { } me
        ? mine.RespecUsed(me.Name, Services.Difficulty) : _progress.RespecUsed(Services.Difficulty);

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act1DenOfEvil;

    // Stage 42 of the architecture's migration: the gate is their profile's RespecTrigger (the Fire Sorceress's: the Den of Evil's
    // reward, Energy above 45), not a Sorceress's Energy alone; a build without one never respecs, as no other class did.
    // (Only the Den of Evil's reward is taken here: Akara's reset is the only one this quest knows.)
    /// <inheritdoc/>
    public override string LogName => "Act1Respec";

    /// <inheritdoc/>
    public override bool IsErrand => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Used() || Services.Player() is not { } player
        || !Wanted(Services.Profile, player, Services.Difficulty, reward => Services.QuestState(reward) is var state
            // (Its reward granted counts: Hell's Den of Evil read "RewardGranted, Unknown2" after Akara's talk, never "completed"
            // in that game, and the reset was passed by for the Countess, run2912 16 December 2026.)
            && (state.IsCompleted() || (state & QuestStatus.RewardGranted) != 0));

    /// <summary>
    /// True when their build asks for the reset now: its trigger is the Den of Evil's reward, its rules hold on
    /// <paramref name="difficulty"/> (the points it no longer spends past the trigger's mark; stage 44: their level reached,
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
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var time = Services.Clock.Time;
        q.Log($"Respec: their points again by the build (energy {bot.Player().BaseStats.GetValue(StatId.Energy)}, mana {bot.Player().GetStat(StatId.MaxMana)}).");
        await bot.TravelAsync(AreaId.RogueEncampment, cancellationToken).ConfigureAwait(false);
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
                Services.PressKey(VirtualKeys.Return);
                nextEnter = time.GetUtcNow().AddSeconds(1);
            }

            return false;
        }

        // Talk, Trade, Reset Stat/Skill Points (seen in the game).
        var done = await Services.ChooseOptionByKeysAsync(MonsterId.Akara, Reset, settle: 5, option: 2, cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var note = $"{time.GetLocalNow():yyyy-MM-dd HH:mm:ss} {(done ? "reset" : "not reset")}";
        if (_progress is ICharacterRespecs mine && Services.Player() is { } me)
            mine.MarkRespecUsed(me.Name, Services.Difficulty, note);
        else
            _progress.MarkRespecUsed(Services.Difficulty, note);
        if (!done)
        {
            Services.Failure("Akara's respec did not reset the points.");
            return;
        }

        q.Log($"Respec: {bot.Player().GetStat(StatId.StatPoints)} stat and {bot.Player().GetStat(StatId.SkillPoints)} skill points to spend again.");
        bot.Proof("respec");
    }
}
