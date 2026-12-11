using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the altar and the Ancients' fight of the SampleBot's RiteOfPassageQuest (QuestsAct5.cs)
// moved verbatim into AncientsTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): the
// altar on Arreat Summit walked to and touched, the three Ancients waited for off their pedestals, then fought one at a
// time, the nearest next, until the quest log says the goal is met (never leaving the area). The bot's calls are the
// seams' (Boss.Fight the FightBoss of ILegacyQuestSteps, CloseDialog ILegacyActQuests'), Bot.Log the quests' logger,
// Stuck a NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same names). Departures,
// and why: the quest holds it and asks it, as for the tactics of stages 56 and 57 (the BossFighter's chain is asked after
// the walk to one boss, and here there are three, woken by the altar); "an Ancient" is the context's test, the old
// list of three its default (RiteOfPassage.TheAncients).

/// <summary>
/// The Ancients on Arreat Summit: the Altar of the Heavens touched, and the three it wakes (Talic, Madawc, Korlic) fought,
/// the nearest first, until all are dead.
/// </summary>
public sealed class AncientsTactic : IBossTactic
{
    private readonly QuestServices _services;
    private readonly ILegacyActQuests _acts;

    /// <summary>The altar and the Ancients through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public AncientsTactic(QuestServices services, ILegacyActQuests acts)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        (_services, _acts) = (services, acts);
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>True on Arreat Summit.</summary>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area == AreaId.ArreatSummit;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// (Stage 62: the act's tactic still fights through the bot's synchronous steps until the quests' stage, 64: its
    /// <see cref="Fight"/> runs and the answer is ready when it returns.)
    /// </remarks>
    public Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default) => Task.FromResult(Fight(context));

    /// <summary>
    /// On Arreat Summit: the altar touched (when the Ancients the context tells are not awake), then each fought, the
    /// nearest next, until the Rite of Passage's goal is met (or 20 s pass with none to fight); true when it is.
    /// </summary>
    public bool Fight(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bot = _services.Bot;
        var clock = _services.Clock;
        bool Done() => bot.QuestState(QuestId.Act5RiteOfPassage).IsGoalMet();
        var altar = bot.PresetPosition(ObjectId.AncientsAltar) ?? throw new NavigationStuckException("Arreat Summit places no altar.");
        bot.WalkTo(altar, arriveWithin: 6);
        // (Alive, not only there: on their pedestals they were taken as awake, and the try ended at once, the fight
        // loop finding none to fight.)
        bool Awake() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0);
        if (!Awake())
        {
            bot.UseObject(ObjectId.AncientsAltar);
            // Their speech, then they come down from their pedestals.
            var until = clock.Time.GetUtcNow().AddSeconds(20);
            while (!Awake() && clock.Time.GetUtcNow() < until)
            {
                _acts.CloseDialog();
                clock.Sleep(TimeSpan.FromMilliseconds(1000), "RiteOfPassageQuest.Run");
            }
        }

        bot.Proof("the Ancients");
        // Rounds until none is left: right after the altar they are not fightable for a moment (each first try ended
        // in 2 s, the next one fought), so up to 20 s with none to fight before giving up.
        var idleSince = clock.Time.GetUtcNow();
        for (var round = 0; round < 30 && !Done() && clock.Time.GetUtcNow() - idleSince < TimeSpan.FromSeconds(20); round++)
        {
            var here = bot.Player().Position;
            var started = clock.Time.GetUtcNow();
            if (bot.ReadMonsters().Where(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0)
                    .MinBy(m => here.DistanceTo(m.Position)) is { } ancient)
                bot.FightBoss(m => m.Id == ancient.Id, ancient.Class.ToString());
            if (clock.Time.GetUtcNow() - started > TimeSpan.FromSeconds(3))
                idleSince = clock.Time.GetUtcNow();
            else
            {
                _acts.CloseDialog();
                clock.Sleep(TimeSpan.FromMilliseconds(500), "RiteOfPassageQuest.Run");
            }
        }

        return Done();
    }
}
