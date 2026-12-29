using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 54 of the architecture's migration: the SampleBot's ClearAreaQuest (Quests.cs), moved verbatim onto QuestActivity: the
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
    private readonly MonsterId _giver;
    private readonly MonsterId? _boss;
    private readonly string? _superUnique;

    /// <summary>
    /// <paramref name="area"/> cleared for <paramref name="quest"/>, at any level the character has, or
    /// <paramref name="boss"/> (or the super unique named <paramref name="superUnique"/>, by superuniques.txt) killed in
    /// it; then back to <paramref name="giver"/>.
    /// </summary>
    public ClearAreaQuest(QuestServices services, QuestId quest, AreaId area, MonsterId giver,
        MonsterId? boss = null, string? superUnique = null)
        : base(services)
    {
        (_quest, _area, _giver, _boss, _superUnique) = (quest, area, giver, boss, superUnique);
    }

    /// <inheritdoc/>
    public override QuestId Quest => _quest;

    /// <inheritdoc/>
    public override bool HasBoss => _boss is not null || _superUnique is not null;

    /// <inheritdoc/>
    public override AreaId? BossLevel => _area;

    // (The SampleBot's IQuest.Title was the id; the quest log's name is QuestActivity's.)

    // The giver has the reward once the goal is met (Tyrael's two skill points for Izual, Atma's for Radament).
    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [_giver];

    // (Hell's Den of Evil holds Gargantuan Beasts and zombies in every game, both immune to cold: Ysmira's Blizzard did nothing, their mercenary
    // died twice at them for 60,000 gold, and three tries ended with a third of the den alive; run4188 21:57-22:04, 26 December 2026. The guides
    // skip what a build cannot hurt. Nothing waits for the den, and the levels and gear of the quests after it are what it takes.)
    // (The Countess and every one of her guards are Dark Stalkers, immune to cold in Hell: 90 s of it hurt none of them, the bot swung a staff at them with a
    // chance to hit of 6 %, and was driven out at 60 % life; run4192 23:06:00-23:07:23, 26 December 2026.)
    /// <summary>Put off while a level to be emptied holds, in every game, monsters the character cannot kill as they are now, or while the character cannot kill the boss of the quest; other bosses are gone to whoever stands round them.</summary>
    /// <param name="context">The run's.</param>
    public override Readiness Readiness(ActivityContext context) =>
        _boss is null && _superUnique is null && Services.Acts.CannotKillIn(_area) is { Count: > 0 } kinds
            ? Activities.Readiness.PutOff($"the character cannot kill the {string.Join(" and the ", kinds)} there yet")
            : _superUnique is { } boss && Services.Acts.CannotKillBoss(_area, boss)
                ? Activities.Readiness.PutOff($"the character cannot kill {boss} yet")
                : base.Readiness(context);

    // (The Countess, immune to cold and fire in Hell, gone to twice with the mercenary dead since Baal, 45 to 69 thousand gold short of them: six minutes, and the game left with
    // half their life gone; run4305 04:01:54-04:08:11, 28 December 2026.)
    /// <summary>As every quest with a boss; and for one the character cannot kill, a dead mercenary is brought back before it, their gold farmed first.</summary>
    public override void BeforeTown()
    {
        base.BeforeTown();
        if (_superUnique is { } boss && !Done() && Services.Profile.Immunity.Mercenary && Services.Acts.Mercenary is { MercenaryDead: not false } them
            && !Services.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0) && Services.Acts.CannotKillBoss(_area, boss))
            (them.NeededAgainstImmunes, them.BossNeedsThem) = (true, true);
    }

    // The most runs begun anew on the way to a boss.
    private const int MostRuns = 3;

    // The goal is met once the quest log has moved on to the reward (or the quest is done): QuestActivity's IsDone.
    // (The rule moved to D2Dotnet.Game.QuestStatusExtensions.IsGoalMet, stage 11.)
    private bool Done() => Services.QuestState(_quest).IsGoalMet();

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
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
        await bot.TravelAsync(area, cancellationToken).ConfigureAwait(false);
        var leftAlive = false;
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
            bool BossInSight() => bot.ReadMonsters().Any(IsBoss);
            // Where the level places the boss (Izual): straight there, by teleport past the packs, not room by room.
            if (boss is { } placed && bot.PresetMonster(placed) is { } lair)
            {
                q.Log($"{name} is placed at {lair}: going there.");
                // (Past guards the character's fighting does nothing to: run4461 21:24:36-21:30:44, 29 December 2026, see RunPast.LittleHurt. Those it hurts are fought where they stand, as
                // the High Council heals Mephisto once it is led to them.)
                bool NoUse() => bot.Acts.Past?.IsFightNoUse() == true;
                for (var runs = 0; ; runs++)
                {
                    var last = runs == MostRuns;
                    await bot.GoToAsync(lair, arriveWithin: 20, name, until: () => BossInSight() || !last && NoUse(), cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (last || BossInSight() || !NoUse())
                        break;
                    await bot.Acts.Past!.RunAsync(bot.Grid.GridHere(), lair, 20, name, BossInSight, cancellationToken).ConfigureAwait(false);
                }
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
                await bot.GoToAsync(at, arriveWithin: 20, name, until: BossInSight, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (superUnique is not null)
            {
                q.Log($"{name}: no preset places it (super unique presets here: {string.Join(", ", presets.Where(p => p.ClassId >= data.Monsters.Count).Select(p => p.ClassId - data.Monsters.Count))}).");
            }

            await bot.ExploreAsync(BossInSight, cancellationToken: cancellationToken).ConfigureAwait(false);
            var seen = BossInSight();
            leftAlive = !await bot.KillBossAsync(IsBoss, name, cancellationToken).ConfigureAwait(false) && seen;
        }
        else
        {
            await bot.ExploreAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var told = false;
        if (!Done())
        {
            q.Log($"{id}: explored {area}; back to {giver} for the quest log.");
            await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
            told = await bot.TalkToAsync(giver, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            bot.Proof($"talked to {giver}");
        }

        q.Log(Done() ? $"{id}: the goal is met." : $"{id}: the quest log has not moved on.");
        bot.Proof(Done() ? $"{id} goal met" : $"{id} not done");
        // A boss killed, or nowhere in the level, and the giver told: this game has none left to count, however often the level is searched.
        // (The game forgot Radament's quest between two games and did not count the kill after it; the character searched the emptied sewers five
        // times more, run4161 11:00-11:10, 26 December 2026.)
        // (Not one left alive: this game has the boss, with the life already taken off it. Blood Raven at 52 % was exchanged for a new one at full life; run4414 09:34:48,
        // 29 December 2026.)
        if (leftAlive && !Done())
            q.Log($"{name} is still alive: back to them in this game.");
        else if (name is not null && told && !Done())
        {
            q.Log($"{name} is not to be had again in this game: a new one, where they stand again.");
            await bot.NewGameAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
