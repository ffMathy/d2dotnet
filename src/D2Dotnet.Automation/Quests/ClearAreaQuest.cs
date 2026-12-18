using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 54 of docs/architecture.md: the SampleBot's ClearAreaQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (bot.Act[area].Presets' NPC presets are
// NpcPresets(), already in the world), Bot.Log the quest's logger, Boss.Fight the library's
// BossFighter. Act 1's Den of Evil, Burial Grounds, Forgotten Tower and Andariel are it (Quests.Act1), and the later
// acts' since their stages (55 to 58).

/// <summary>
/// A quest whose goal is to clear a level (the Den of Evil) or to kill one monster in it (Blood Raven in the Burial
/// Grounds): travel there, explore the level until the goal is met, and go back to the quest giver, whose talk moves the
/// quest log on (the game shows a kill in the log only after that, or after a new game).
/// </summary>
public class ClearAreaQuest : QuestActivity
{
    private readonly QuestId _quest;
    private readonly AreaId _area;
    private readonly int _minimumLevel;
    private readonly MonsterId _giver;
    private readonly MonsterId? _boss;
    private readonly string? _superUnique;

    /// <summary>
    /// <paramref name="area"/> cleared for <paramref name="quest"/> from <paramref name="minimumLevel"/>, or
    /// <paramref name="boss"/> (or the super unique named <paramref name="superUnique"/>, by superuniques.txt) killed in
    /// it; then back to <paramref name="giver"/>.
    /// </summary>
    public ClearAreaQuest(QuestServices services, QuestId quest, AreaId area, int minimumLevel, MonsterId giver,
        MonsterId? boss = null, string? superUnique = null)
        : base(services)
    {
        (_quest, _area, _minimumLevel, _giver, _boss, _superUnique) = (quest, area, minimumLevel, giver, boss, superUnique);
    }

    /// <inheritdoc/>
    public override QuestId Quest => _quest;

    // (The SampleBot's IQuest.Title was the id; the quest log's name is QuestActivity's.)

    /// <inheritdoc/>
    public override int MinimumLevel(ActivityContext context) => _minimumLevel;

    // The giver has the reward once the goal is met (Tyrael's two skill points for Izual, Atma's for Radament).
    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [_giver];

    // The goal is met once the quest log has moved on to the reward (or the quest is done): QuestActivity's IsDone.
    // (The rule moved to D2Dotnet.Game.QuestStatusExtensions.IsGoalMet, stage 11.)
    private bool Done() => Services.QuestState(_quest).IsGoalMet();

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var id = _quest;
        var area = _area;
        var boss = _boss;
        var superUnique = _superUnique;
        var giver = _giver;
        var name = boss?.ToString() ?? superUnique;
        q.Log($"{id}: to {area}{(name is not null ? $" for {name}" : "")}.");
        await foreach (var mark in bot.Travel(area)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (name is not null)
        {
            // Explore until the boss is in sight, then fight it. A super unique of a common class (the Countess, a Dark
            // Stalker) is the level's only super unique.
            // A super unique named: that one, by its superuniques.txt name (Shenk, not Dac Farren in the same level);
            // else, or when the table does not know the name, the level's super unique.
            var data = Services.Data;
            bool Named(Monster m) => m.SuperUniqueId is { } su && data.SuperUniques.Find(su) is { } info
                && string.Equals(info.Code.Replace(" ", ""), superUnique!.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            var known = superUnique is not null && data.SuperUniques.Any(s => string.Equals(s.Code.Replace(" ", ""),
                superUnique.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
            if (superUnique is not null && !known)
                q.Log($"Warning: no super unique named {superUnique} in superuniques.txt: any super unique counts as the boss.");
            bool IsBoss(Monster m) => m.IsEnemy && (boss is { } target ? m.Class == target
                : m.Type == MonsterType.SuperUnique && (!known || Named(m)));
            // Where the level places the boss (Izual): straight there, by teleport past the packs, not room by room.
            if (boss is { } placed && bot.PresetMonster(placed) is { } lair)
            {
                q.Log($"{name} is placed at {lair}: going there.");
                await foreach (var mark in bot.GoTo(lair, arriveWithin: 20, name, until: () => bot.ReadMonsters().Any(IsBoss))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            // A super unique the level places (Shenk at the Bloody Foothills' far end, never seen in two explorations of
            // all its rooms): straight there too. Presets name one as monstats.txt's row count plus its row.
            // (The map's NPC presets come from the seam in the world already: here.ToWorld(spot.Position) was.)
            var presets = superUnique is not null ? Services.NpcPresets() : [];
            if (superUnique is not null && known
                && data.SuperUniques.FirstOrDefault(s => string.Equals(s.Code.Replace(" ", ""), superUnique.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) is { } su
                && presets.Where(p => p.ClassId == data.Monsters.Count + su.Index).Select(p => (Point?)p.Position).FirstOrDefault() is { } at)
            {
                q.Log($"{name} is placed at {at}: going there.");
                await foreach (var mark in bot.GoTo(at, arriveWithin: 20, name, until: () => bot.ReadMonsters().Any(IsBoss))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
            else if (superUnique is not null)
            {
                q.Log($"{name}: no preset places it (super unique presets here: {string.Join(", ", presets.Where(p => p.ClassId >= data.Monsters.Count).Select(p => p.ClassId - data.Monsters.Count))}).");
            }

            await foreach (var mark in bot.Explore(() => bot.ReadMonsters().Any(IsBoss))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.KillBoss(IsBoss, name, new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        else
        {
            await foreach (var mark in bot.Explore()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!Done())
        {
            q.Log($"{id}: explored {area}; back to {giver} for the quest log.");
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.TalkTo(giver, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            bot.Proof($"talked to {giver}");
        }

        q.Log(Done() ? $"{id}: the goal is met." : $"{id}: the quest log has not moved on.");
        bot.Proof(Done() ? $"{id} goal met" : $"{id} not done");
    }
}
