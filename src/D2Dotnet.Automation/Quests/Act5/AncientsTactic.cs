using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the altar and the Ancients' fight of the SampleBot's RiteOfPassageQuest (QuestsAct5.cs)
// moved verbatim into AncientsTactic, an encounter-specific IBossTactic beside the quest that uses it (section 3): the
// altar on Arreat Summit walked to and touched, the three Ancients waited for off their pedestals, then fought one at a
// time, the nearest next, until the quest log says the goal is met (never leaving the area). The bot's calls became the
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
    private readonly StepScope _steps = new();

    private readonly QuestServices _services;
    /// <summary>The altar and the Ancients through <paramref name="services"/>.</summary>
    public AncientsTactic(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>
    /// Whether a trip to town now would only undo the fight: the Ancients are awake and the character can hurt every one left. The game sets all
    /// three back, whole, when the character leaves the summit. With one left that is immune to them, leaving is right: only the mercenary
    /// hurts it, and the three come back with other modifiers.
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters about.</param>
    /// <param name="immune">Whether the character cannot hurt a monster.</param>
    // (The mercenary dead 13 s after they woke, two of the three dead and Talic at 60 %, the character at 93 % life: off to town for the mercenary, "Talic
    // is next", and all three met again; run4185 18:57:43-18:57:58, 26 December 2026. That time Madawc, at 97 %, was immune.)
    public static bool FightLostByLeaving(MainPlayer player, IEnumerable<Monster> monsters, Func<Monster, bool> immune)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(immune);
        if (player.Area != AreaId.ArreatSummit)
            return false;
        var left = monsters.Where(m => m.IsEnemy && RiteOfPassage.Ancients.Contains(m.Class) && m.LifePercent > 0).ToList();
        return left.Count > 0 && !left.Any(immune);
    }

    /// <summary>True on Arreat Summit.</summary>
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.Area == AreaId.ArreatSummit;
    }

    /// <summary>
    /// On Arreat Summit: the altar touched (when the Ancients the context tells are not awake), then each fought, the
    /// nearest next, until the Rite of Passage's goal is met (or 20 s pass with none to fight); true when it is.
    /// </summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        return await FightCore(context, cancellationToken).ConfigureAwait(false);
    }


    private async Task<bool> FightCore(BossContext context, CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        bool Done() => bot.QuestState(QuestId.Act5RiteOfPassage).IsGoalMet();
        var altar = bot.PresetPosition(ObjectId.AncientsAltar) ?? throw new NavigationStuckException("Arreat Summit places no altar.");
        await bot.WalkAsync(altar, arriveWithin: 6, what: "the Ancients' altar", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Alive, not only there: on their pedestals they were taken as awake, and the try ended at once, the fight
        // loop finding none to fight.)
        bool Awake() => bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0);
        if (!Awake())
        {
            // (What else is about the altar first: it would join them. The Ancients on their pedestals are not fought.)
            await _steps.MarkAsync("clearing round the Ancients' altar", cancellationToken).ConfigureAwait(false);
            await bot.ClearBeforeCallingAsync([altar], "altar", m => context.IsBoss(m), cancellationToken).ConfigureAwait(false);
            // (Potions and mana before they are called, not from the fight: the game sets the three back to their pedestals, whole, once a portal is opened or
            // the summit left. Woken with one healing potion in the belt, Ysmira left for mana with one of them dead and one at 42 %, and met all three
            // anew; run4070 07:41:05-07:42:33, 25 December 2026.)
            await bot.ManaUpForAsync("the Ancients", QuestServices.CastsForTheAncients, cancellationToken).ConfigureAwait(false);
            // (And their mercenary: once the three are awake no trip is made for them, see FightLostByLeaving.)
            if (bot.Acts.BringBackMercenary?.Invoke() is { } why)
                throw new NeedTownException($"{why}; the Ancients are next");
            // (A trapper's traps first: they shoot as the three come down.)
            if (bot.Acts.Precast is { } precast)
                await precast.LayTrapsAsync(altar, "by the altar before the Ancients wake", cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.UseObjectAsync(ObjectId.AncientsAltar, cancellationToken: cancellationToken).ConfigureAwait(false);
            // Their speech, then they come down from their pedestals. The speech is the altar's, not an NPC's dialog, and no
            // flag of the game's shows it: closed as a player closes it, Space first, then Escape (the game's menu it opens
            // when nothing else is up closed again). (Let run, it held them 32 s at the altar with none awake, and they left,
            // run3645 17:19:30 to 17:20:02, 19 December 2026.)
            var until = clock.Time.GetUtcNow().AddSeconds(20);
            var keys = new[] { (int)' ', VirtualKeys.Escape };
            for (var press = 0; !Awake() && clock.Time.GetUtcNow() < until; press++)
            {
                await _services.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                if (press < keys.Length)
                {
                    _services.PressKey(keys[press]);
                    if (bot.ReadMenus().QuitMenu)
                        _services.PressKey(VirtualKeys.Escape);
                }

                // (A second between the speech's closings, ended the moment they are awake.)
                if (await clock.UntilAsync(Awake, TimeSpan.FromSeconds(1), "RiteOfPassageQuest.Run", cancellationToken).ConfigureAwait(false) && press < keys.Length)
                    QuestSteps.Log(_services.Logger, $"The Ancients awake after {(keys[press] == ' ' ? "Space" : "Escape")} on their speech.");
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
            {
                await bot.Bus.InvokeAsync<bool>(new Combat.FightBoss(m => m.Id == ancient.Id, bot.NameOf(ancient.Class)), cancellationToken).ConfigureAwait(false);
            }
            if (clock.Time.GetUtcNow() - started > TimeSpan.FromSeconds(3))
                idleSince = clock.Time.GetUtcNow();
            else
            {
                await _services.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                // (Kept: the pace between tries while they cannot be fought yet; nothing the reader has says when they can.)
                await clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RiteOfPassageQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        return Done();
    }
}
