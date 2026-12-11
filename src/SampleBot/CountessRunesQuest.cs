using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Runes from the Countess for a runeword worth having: when a runeword her runes do not make yet would be clearly
/// better than what she or the mercenary wears (in its best base kind), and every rune it still needs is one the
/// Countess drops often at this difficulty (see <see cref="D2Dotnet.Automation.Items.RunewordPlanner.CountessTarget"/>: Normal up to Ral, Nightmare up
/// to Io, Hell up to Ist, the low ones far the likeliest), three Countess runs, a new game each; then the game goes on
/// for 20 minutes before three more. The base is bought by the shop hunt, the runeword made by the town chores.
/// </summary>
internal sealed class CountessRunesQuest : IQuest
{
    // The runs in a row before the game goes on, and how long it goes on before the next three.
    private const int RunsInARow = 3;
    private static readonly TimeSpan Between = TimeSpan.FromMinutes(20);

    /// <summary>The runeword gain (as gear is weighed: about this much life's worth) that is worth the runs.</summary>
    private const double WorthRuns = 30;

    private int _runsLeft = RunsInARow;
    private DateTime _nextRound = DateTime.MinValue;
    private D2Dotnet.Automation.Items.CountessRunewordPlan? _target;
    private DateTime _targetAt = DateTime.MinValue;

    // (The Forgotten Tower's id: her runs are in its cellar. It is done by its own quest; this one is never "done".)
    public QuestId Id => QuestId.Act1TheForgottenTower;

    public string Title => _target is { } t ? $"Countess runes for {t.Plan.Runeword.Name}" : "Countess runes";

    public int MinimumLevel => 12;

    public bool IsDone(Bot bot)
    {
        if (DateTime.UtcNow < _nextRound || bot.Reader.ReadMainPlayer() is not { } player || player.Level < MinimumLevel)
            return true;
        // (Worked out again every 5 minutes: it weighs every runeword in every base kind.)
        if (DateTime.UtcNow - _targetAt > TimeSpan.FromMinutes(5))
        {
            _targetAt = DateTime.UtcNow;
            _target = bot.Runewords.CountessTarget(bot.Act.Difficulty, WorthRuns);
        }

        return _target is null;
    }

    public void Run(Bot bot)
    {
        if (_target is not { } target)
            return;
        var missing = target.Missing.Where(r => !bot.HasItem(r)).Distinct().ToList();
        if (missing.Count == 0)
        {
            Bot.Log($"Countess runes: the runes for {target.Plan.Runeword.Name} are all owned now.");
            _targetAt = DateTime.MinValue;
            return;
        }

        Bot.Log($"Countess runes for {target.Plan} (missing {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, "
                + $"about {target.Runs:F0} runs; run {RunsInARow - _runsLeft + 1} of {RunsInARow}).");
        using var reason = Bot.Because($"{target.Plan} wants {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, which the Countess drops: run {RunsInARow - _runsLeft + 1} of {RunsInARow}");
        bot.TravelTo(AreaId.TowerCellarLevel5);
        bool IsCountess(Monster m) => m.IsEnemy && m.Type == MonsterType.SuperUnique;
        bot.ExploreLevel(until: () => bot.Reader.ReadMonsters().Any(IsCountess));
        Boss.Fight(bot, IsCountess, "The Countess");
        Clock.Sleep(TimeSpan.FromMilliseconds(800), "CountessRunesQuest.Run");
        bot.PickUpNearby(30);
        if (--_runsLeft <= 0)
        {
            _runsLeft = RunsInARow;
            _nextRound = DateTime.UtcNow + Between;
            _targetAt = DateTime.MinValue;
            Bot.Log($"Countess runes: {RunsInARow} runs done; on with the game, three more in {Between.TotalMinutes:F0} minutes if still wanted.");
        }

        bot.Session.NewGame();
    }
}
