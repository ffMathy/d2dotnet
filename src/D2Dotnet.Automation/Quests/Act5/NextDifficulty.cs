using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md, section 9's CompleteGameGoal: the difficulty's end of the SampleBot's QuestRunner.Run
// (Quests.cs) moved verbatim into an activity: Hell is the last; else Tyrael and his red portal (TheEnd.Enter), then a game
// on the next difficulty, from the character selection when the portal left her there, else by a new game. The bot's calls
// are the seams' (Session.StartFromCharacterSelection and NewGameOn ILegacyActQuests', bot.Act.Difficulty its
// Difficulty), Bot.Log the quests' logger, BotStopped the AutomationStoppedException it names. Departures, and why: its
// Readiness is Ready only once every quest it is given is done (section 9: being last is not its guard, a blocked quest
// must never let her move on with that quest undone), which QuestRunner.Run had by running it only after its goal was
// achieved; QuestRunner.Run still runs the next difficulty's quests itself, by calling Advance and itself again, until
// the GameAgent's CompleteGame goal of stage 59 has it among its candidates.

/// <summary>
/// On to the next difficulty once the quests of this one are done: Tyrael's red portal in the Worldstone Chamber taken
/// (<see cref="TheEnd"/>), then a game on the next difficulty. Nothing is beyond Hell.
/// </summary>
public sealed class NextDifficulty : IActivity
{
    private readonly QuestServices _services;
    private readonly ILegacyActQuests _acts;
    private readonly IReadOnlyList<IActivity> _quests;

    /// <summary>
    /// The next difficulty through <paramref name="services"/> and <paramref name="acts"/>, once every one of
    /// <paramref name="quests"/> is done.
    /// </summary>
    public NextDifficulty(QuestServices services, ILegacyActQuests acts, IReadOnlyList<IActivity> quests)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(quests);
        (_services, _acts, _quests) = (services, acts, quests);
    }

    /// <summary>What it is, as a player says it: "On to Nightmare", or "Hell is done".</summary>
    public string Title => _acts.Difficulty == Difficulty.Hell ? "Hell is done" : $"On to {_acts.Difficulty + 1}";

    /// <inheritdoc/>
    public string LogName => nameof(NextDifficulty);

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <summary>True in Hell: there is no difficulty beyond it.</summary>
    public bool IsDone(ActivityContext context) => _acts.Difficulty == Difficulty.Hell;

    /// <summary>Ready once every quest it was given is done.</summary>
    public Readiness Readiness(ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _quests.FirstOrDefault(q => !q.IsDone(context)) is { } left
            ? Activities.Readiness.NotYet($"{left.Title} is not done yet on {_acts.Difficulty}")
            : Activities.Readiness.Ready;
    }

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => AdvanceAsync(cancellationToken);

    /// <summary>
    /// The difficulty's end: Tyrael and his red portal, then a game on the next difficulty (Normal, Nightmare, Hell), from
    /// its first quest. False in Hell, where there is none beyond; throws when no game on the next one could be started.
    /// </summary>
    public async Task<bool> AdvanceAsync(CancellationToken cancellationToken = default)
    {
        var done = _acts.Difficulty;
        if (done == Difficulty.Hell)
        {
            Log("Hell is done: there is no difficulty beyond it.");
            return false;
        }

        var next = done + 1;
        Log($"{done} is done: on to {next}.");
        var started = await new TheEnd(_services, _acts).EnterAsync(cancellationToken).ConfigureAwait(false)
            ? await _acts.StartFromCharacterSelectionAsync(next, cancellationToken).ConfigureAwait(false)
            : await _acts.NewGameOnAsync(next, cancellationToken).ConfigureAwait(false);
        if (!started || _acts.Difficulty != next)
            throw new AutomationStoppedException($"Could not start a game on {next}: in a game on {_acts.Difficulty}.");
        _services.Bot.Proof($"{next} begun");
        return true;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);
}
