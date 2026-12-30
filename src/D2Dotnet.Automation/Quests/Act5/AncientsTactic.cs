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
/// the one killed soonest first, until all are dead.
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
    /// one killed soonest next, until the Rite of Passage's goal is met (or 20 s pass with none to fight); true when it is. Turned to stone meanwhile, they are woken again.
    /// </summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        for (var times = 1; ; times++)
        {
            if (await FightCore(context, cancellationToken).ConfigureAwait(false) is { } done)
                return done;
            if (times == WokenAgain || _services.Player().Area != AreaId.ArreatSummit)
                return false;
            QuestSteps.Log(_services.Logger, "The Ancients are stone again and the quest is not done: woken once more.");
        }
    }

    // How many times they are woken again in one try, once they turned to stone in the midst of the fight.
    private const int WokenAgain = 3;

    // None to fight for so long, and none awake: they are stone. (Right after the altar none can be fought for a moment.)
    private static readonly TimeSpan StoneAfter = TimeSpan.FromSeconds(5);

    // (Alive, not only there: on their pedestals they were taken as awake, and the try ended at once, the fight loop finding none to fight.)
    private bool Awake(BossContext context) => _services.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0);


    // Whether the quest is done; null: they were awake, and are stone again.
    private async Task<bool?> FightCore(BossContext context, CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        bool Done() => bot.QuestState(QuestId.Act5RiteOfPassage).IsGoalMet();
        var altar = bot.PresetPosition(ObjectId.AncientsAltar) ?? throw new NavigationStuckException("Arreat Summit places no altar.");
        await bot.WalkAsync(altar, arriveWithin: 6, what: "the Ancients' altar", cancellationToken: cancellationToken).ConfigureAwait(false);
        bool Awake() => this.Awake(context);
        // (Come back to awake and hurt: not thrown away for another roll.)
        var begun = bot.ReadMonsters().Any(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent is > 0 and < 100);
        if (!Awake())
        {
            // (No portal to turn them to stone again with: Madawc, 21 times as long to kill, was refused and fought all the same, dead in 5 s; run4258
            // 14:14:42-14:14:48, 27 December 2026.)
            MorePortals();
            // (What else is about the altar first: it would join them. The Ancients on their pedestals are not fought.)
            await _steps.MarkAsync("clearing round the Ancients' altar", cancellationToken).ConfigureAwait(false);
            await bot.ClearBeforeCallingAsync([altar], "altar", m => context.IsBoss(m), cancellationToken).ConfigureAwait(false);
            // (Potions and mana before they are called, not from the fight: the game sets the three back to their pedestals, whole, once a portal is opened or
            // the summit left. Woken with one healing potion in the belt, Ysmira left for mana with one of them dead and one at 42 %, and met all three
            // anew; run4070 07:41:05-07:42:33, 25 December 2026.)
            await bot.ManaUpForAsync("the Ancients", QuestServices.CastsForTheAncients, cancellationToken).ConfigureAwait(false);
            // (And their mercenary: once the three are awake no trip is made for them, see FightLostByLeaving.)
            if (bot.Acts.BringBackMercenary?.Invoke() is { } why)
                throw new NeedTownException($"{why}; the Ancients are next") { Errand = true };
            NoCurse();
            // (A trapper's traps first: they shoot as the three come down.)
            await TrapsReadyAsync(altar, cancellationToken).ConfigureAwait(false);
            await WakeAsync(Awake, cancellationToken).ConfigureAwait(false);
        }

        for (var rolls = 1; !begun && Awake() && NotThese(context, rolls) is { } bad; rolls++)
        {
            QuestSteps.Log(_services.Logger, $"The Ancients' roll {rolls} is refused, {bad}: a town portal turns them to stone, and the altar wakes them with other modifiers.");
            await _steps.MarkAsync("sending the Ancients back to their pedestals, for easier ones", cancellationToken).ConfigureAwait(false);
            // (3 s caps the look for the statues: the game sets the three back as the portal opens.)
            await OffThePedestalsAsync(altar, cancellationToken).ConfigureAwait(false);
            // (At once: nothing strikes once it stands, and every step clear of them first is another second of all three's blows.)
            if (!await (bot.Acts.PortalAtOnce?.Invoke(cancellationToken) ?? bot.OpenPortalHereAsync(cancellationToken)).ConfigureAwait(false)
                || !await clock.UntilAsync(() => !Awake(), TimeSpan.FromSeconds(3), "AncientsTactic.Statues", cancellationToken).ConfigureAwait(false))
                break;
            // (The three are stone, and the portal stands: the moment for more scrolls, not the last roll fought whatever it is.)
            MorePortals();
            NoCurse();
            await MercenaryHealedAsync(cancellationToken).ConfigureAwait(false);
            await bot.WalkAsync(altar, arriveWithin: 6, what: "the Ancients' altar", cancellationToken: cancellationToken).ConfigureAwait(false);
            await TrapsReadyAsync(altar, cancellationToken).ConfigureAwait(false);
            await WakeAsync(Awake, cancellationToken).ConfigureAwait(false);
        }

        bot.Proof("the Ancients");
        if (bot.Acts.SecondsToKill is { } takes && bot.Player() is var fighter
            && bot.ReadMonsters().Where(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0).Select(m => (m.Class, Seconds: takes(fighter, m))).Where(m => m.Seconds > 0).ToList() is { Count: > 0 } each)
            QuestSteps.Log(_services.Logger, $"The Ancients are fought as they woke, by what the character's skills do to each: {string.Join(", ", each.OrderBy(m => m.Seconds).Select(m => $"{bot.NameOf(m.Class)} in {Math.Min(999, m.Seconds):0} s"))}.");
        // The one killed soonest first, by what their skills do to it: with each that falls fewer strike at them, and the mercenary has the hardest one meanwhile.
        // (The nearest first was Korlic, 30 s of the fight for 3 % of the life of the one their skills do least to, Talic beside them; run4257 13:54:54-13:55:41,
        // 27 December 2026.)
        // Rounds until none is left: right after the altar they are not fightable for a moment (each first try ended
        // in 2 s, the next one fought), so up to 20 s with none to fight before giving up.
        var idleSince = clock.Time.GetUtcNow();
        var woke = Awake();
        // (A round fought is none of the thirty: they change from one to another many times.)
        for (var idle = 0; idle < 30 && !Done() && clock.Time.GetUtcNow() - idleSince < TimeSpan.FromSeconds(20);)
        {
            var player = bot.Player();
            var here = player.Position;
            var started = clock.Time.GetUtcNow();
            if (bot.ReadMonsters().Where(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0)
                    .OrderBy(m => bot.Acts.SecondsToKill?.Invoke(player, m) ?? 0).ThenBy(m => here.DistanceTo(m.Position)).FirstOrDefault() is { } ancient)
            {
                await bot.Bus.InvokeAsync<bool>(new Combat.FightBoss(m => m.Id == ancient.Id, bot.NameOf(ancient.Class)), cancellationToken).ConfigureAwait(false);
            }
            // (One fought for a second: on to the next at once, no pause in the midst of them.)
            if (clock.Time.GetUtcNow() - started > TimeSpan.FromSeconds(1))
                idleSince = clock.Time.GetUtcNow();
            else if (woke && clock.Time.GetUtcNow() - idleSince > StoneAfter && !Awake())
            {
                return null;
            }
            else
            {
                idle++;
                await _services.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                // (Kept: the pace between tries while they cannot be fought yet; nothing the reader has says when they can.)
                await clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RiteOfPassageQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        return Done();
    }

    // Not on a pedestal as the three turn to stone: the statue stands round the character then, who cannot take a step.
    // (On Madawc's, ten steps from the altar: thirty seconds of "Walk stalled", and the game left with 47,000 gold's worth of mercenary; run4532 18:46:59-18:47:30, 30 December 2026.)
    private async Task OffThePedestalsAsync(Point altar, CancellationToken cancellationToken)
    {
        var here = _services.Player().Position;
        if (new[] { ObjectId.AncientStatue1, ObjectId.AncientStatue2, ObjectId.AncientStatue3 }.Any(s => _services.PresetPosition(s) is { } at && at.DistanceTo(here) <= Pedestal))
            await _services.WalkAsync(altar, arriveWithin: 6, what: "the Ancients' altar", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // How near its middle a statue holds the character.
    private const int Pedestal = 4;

    // The mercenary's life back before the three wake again: nothing hurts them while the three are stone. (Struck for a second or two at each roll, by one of the three after another, the potion
    // they were given not at work yet: 68, 17 and 32 % at three wakings in a row, dead at the fourth, before any fight and for 48,000 gold; run4532 18:28:39-18:28:48, 30 December 2026.)
    private async Task MercenaryHealedAsync(CancellationToken cancellationToken)
    {
        int? Life() => _services.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.LifePercent > 0)?.LifePercent;
        if (Life() is null or >= MercenaryWell)
            return;
        // (The heartbeat gives them the potion. The cap is for a belt with none to spare: the healer then, 20 s there and back.)
        await _steps.MarkAsync("letting the mercenary heal before the Ancients wake again", cancellationToken).ConfigureAwait(false);
        await _services.Clock.UntilAsync(() => Life() is null or >= MercenaryWell, TimeSpan.FromSeconds(8), "AncientsTactic.MercenaryHealed", cancellationToken).ConfigureAwait(false);
        if (Life() is < MercenaryHurt and var left)
            throw new NeedTownException($"The mercenary is at {left}% with no potion for them, and the Ancients are next: to the healer") { Errand = true };
    }

    // From what share of their life the mercenary lasts the second or two of a waking, and below which not another one.
    private const int MercenaryWell = 70, MercenaryHurt = 50;

    // Those of a trapper's traps that are gone, laid by the altar again before each waking: whichever roll is fought begins with all of them. (Laid before the first waking alone, two were left
    // at the fourth, the one fought, and the game took none beside Korlic: five stood 6 s into it; run4531 18:08:48-18:08:54, 30 December 2026.)
    private async Task TrapsReadyAsync(Point altar, CancellationToken cancellationToken)
    {
        if (_services.Acts.Precast is { } precast)
            await precast.LayTrapsAsync(altar, "by the altar before the Ancients wake", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // In Hell, where they are woken anew until they can be fought: one portal for that and one to leave by, or to town for more.
    private void MorePortals()
    {
        if (_services.Difficulty == Difficulty.Hell && new Inventory { Items = _services.ReadItems() }.TownPortalCharges() <= 1)
            throw new NeedTownException("Hardly a town portal left to wake the Ancients anew with: to town for more") { Errand = true };
    }

    // A curse of theirs lasts on through the next wakings, whatever the next three are: the healer lifts it while they are stone.
    // (Struck by the Cursed of one roll, their blows taken at double through five more, and the sixth was fought so: 100 % to 13 % in a second, three rejuvenation potions drunk, and the
    // game left at 18 %; run4535 19:09:11-19:09:26, 30 December 2026.)
    private void NoCurse()
    {
        if (Town.HealInTownHandler.Cursed(_services.Player()))
            throw new NeedTownException("Cursed, and the Ancients are next: to the healer first") { Errand = true };
    }

    // The altar touched, and their speech closed until the first of them comes down.
    private async Task WakeAsync(Func<bool> awake, CancellationToken cancellationToken)
    {
        var (bot, clock) = (_services, _services.Clock);
        await bot.UseObjectAsync(ObjectId.AncientsAltar, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Their speech, then they come down from their pedestals. The speech is the altar's, not an NPC's dialog, and no
        // flag of the game's shows it: closed as a player closes it, Space first, then Escape (the game's menu it opens
        // when nothing else is up closed again). (Let run, it held them 32 s at the altar with none awake, and they left,
        // run3645 17:19:30 to 17:20:02, 19 December 2026.)
        var until = clock.Time.GetUtcNow().AddSeconds(20);
        var keys = new[] { (int)' ', VirtualKeys.Escape };
        for (var press = 0; !awake() && clock.Time.GetUtcNow() < until; press++)
        {
            // (Their speech is closed and none has come down: the altar did not take the touch, a moment after the portal had set them back. Touched once, the character
            // stood there for 36 s, and the game was left with the way up cleared and the mercenary paid for; run4541 20:24:00-20:24:39, 30 December 2026.)
            if (press > keys.Length)
            {
                QuestSteps.Log(_services.Logger, "The altar woke none of the Ancients: touched again.");
                await bot.UseObjectAsync(ObjectId.AncientsAltar, cancellationToken: cancellationToken).ConfigureAwait(false);
                press = 0;
                if (awake())
                    break;
            }

            await _services.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (press < keys.Length)
            {
                _services.PressKey(keys[press]);
                if (bot.ReadMenus().QuitMenu)
                    _services.PressKey(VirtualKeys.Escape);
            }

            // (A second between the speech's closings, ended the moment they are awake.)
            if (await clock.UntilAsync(awake, TimeSpan.FromSeconds(1), "RiteOfPassageQuest.Run", cancellationToken).ConfigureAwait(false) && press < keys.Length)
                QuestSteps.Log(_services.Logger, $"The Ancients awake after {(keys[press] == ' ' ? "Space" : "Escape")} on their speech.");
        }

        // (All three, so that each one's modifiers are read; 1 s caps the look.)
        if (awake())
            await clock.UntilAsync(() => bot.ReadMonsters().Count(m => m.IsEnemy && RiteOfPassage.Ancients.Contains(m.Class) && m.LifePercent > 0) >= 3,
                TimeSpan.FromSeconds(1), "AncientsTactic.AllAwake", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The most rolls refused for one the character cannot hurt, and for ones only hard to fight.</summary>
    // (A roll refused takes 2.5 s and one scroll, and no life: six in 13 s. The seventh was fought, there being no more, and its cursing Talic drove Ysmira
    // out after 13 s; run4256 13:40:58-13:41:26, 27 December 2026.
    // Of 145 rolls in Hell that day one in five had none of the elements refused below.)
    // (By 225 rolls one in 64 passes them all: 6,400 gold of scrolls and three minutes, where a fight lost takes 40,000 gold of rejuvenation potions. At 20 most fights would
    // have been with whatever the 21st rolled.)
    internal const int RollsForImmune = 150, RollsForHard = 100;

    // What makes one of them hard to fight, though it can be killed as soon as without.
    private static readonly IReadOnlyList<(MonsterMod Mod, string Name)> Hard =
        [(MonsterMod.ExtraStrong, "Extra Strong"), (MonsterMod.ExtraFast, "Extra Fast"), (MonsterMod.ManaBurn, "Mana Burn")];

    // From how many times its plain length on the kill of one is too long.
    // (Korlic and Talic Lightning Enchanted, so that Static Field took nothing from either, which otherwise halves both in 2 s, and Madawc Cold Enchanted: Korlic at 94 %
    // after 47 s, and dead there; run4257 13:54:54-13:55:41, 27 December 2026.)
    private const double SlowerAtMost = 1.5;

    // As long as one of the three, and no more than one, may take: half a minute more of the fight, for more than twice as many rolls fought.
    // (Of the twelve modifiers they may roll in Hell a character whose attacks are lightning and fire can fight all but six, or five where one of the three may have the 20 points on every
    // resistance: one roll in 170 passes the one way, one in 80 the other. 160 rolls in half an hour, 1.7 times as long the reason of 19, and none fought but the first;
    // run4531-run4534, 30 December 2026.)
    private const double OneSlowerAtMost = 2;

    // Why the three as they woke are not fought: one the character cannot hurt though other modifiers would let them, or, in Hell, where each has two
    // modifiers, one that burns their mana, or more than one among Extra Strong, Extra Fast and Cursed over the three. Null: they are.
    // (PureDiablo's Rite of Passage page, https://www.purediablo.com/diablo-2/rite-of-passage: "if one or more of them have very difficult or impossible mods, respawn
    // them by casting a Town Portal". Hell, 27 December 2026: Korlic Magic Resistant and Talic's axe for 71 % of a cursed character's life, out after 9 s, run4255
    // 13:30:01-13:30:09; Korlic Magic Resistant and Extra Strong, out with Talic at 7 %, 13:31:11-13:31:41.)
    private string? NotThese(BossContext context, int rolls)
    {
        var player = _services.Player();
        var awake = _services.ReadMonsters().Where(m => m.IsEnemy && context.IsBoss(m) && m.LifePercent > 0).ToList();
        var queries = _services.Acts.Monsters;
        double Slower(Monster m) => _services.Acts.SecondsToKill is { } seconds && seconds(player, m) is > 0 and var rolled
            && seconds(player, queries.AsInEveryGame(m)) is > 0 and < double.PositiveInfinity and var plain ? rolled / plain : 1;
        return Refused(awake, m => queries.IsImmuneAnywhere(player, m) && !queries.IsImmuneEveryGame(player, m), Slower, _services.Difficulty, rolls, _services.Profile.UsesMana,
            _services.Profile.Style.Kind is Characters.CombatKind.Trapper or Characters.CombatKind.Summoner) is var (ancient, why)
            ? $"{_services.NameOf(ancient.Class)} {why}"
            : null;
    }

    /// <summary>Which of the three as they woke is not fought, and why; null: they are fought as they are.</summary>
    /// <param name="awake">The three.</param>
    /// <param name="immuneByRoll">Whether the character cannot hurt one, by a modifier another roll may not have.</param>
    /// <param name="slower">How many times as long as without the modifiers it rolled the character needs to kill one.</param>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="rolls">How many times they have woken.</param>
    /// <param name="usesMana">Whether the character fights with mana.</param>
    /// <param name="strikesOn">Whether what they fight with strikes on when their mana is gone (traps, summoned ones), and no hop of theirs needs it.</param>
    internal static (Monster Ancient, string Why)? Refused(IReadOnlyList<Monster> awake, Func<Monster, bool> immuneByRoll, Func<Monster, double> slower,
        Difficulty difficulty, int rolls, bool usesMana = true, bool strikesOn = false)
    {
        if (rolls <= RollsForImmune && awake.FirstOrDefault(immuneByRoll) is { } immune)
            return (immune, "resists every skill the character has");
        var longer = rolls <= RollsForImmune ? awake.Select(m => (Ancient: m, Times: slower(m))).Where(m => m.Times >= SlowerAtMost).OrderByDescending(m => m.Times).ToList() : [];
        if (longer is [{ Ancient: var tough } found, ..] && (longer.Count > 1 || found.Times >= OneSlowerAtMost))
            return (tough, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"would take {found.Times:0.0} times as long to kill as without what it rolled"));
        if (rolls > RollsForHard || difficulty != Difficulty.Hell)
            return null;
        // (Talic's blows took the mana of a Sorceress from 413 to 16 within 7 s, and none was left to hop with; run4258 14:21:19-14:21:26, the same day.)
        // (A trapper's five traps shoot on without any, and sixteen potions lay the next: hard like an extra strong one, no more. By all the pairs the three can wake with, one roll in 49 is
        // then fought and not one in 68; 4 of 787 were, 30 December 2026.)
        if (usesMana && !strikesOn && awake.FirstOrDefault(m => m.Mods.Contains((int)MonsterMod.ManaBurn)) is { } burns)
            return (burns, "burns mana away");
        // (Its blows bring Amplify Damage upon the character, which takes 100 off their physical resistance: all three strike for twice as much, not the one alone. The one hard
        // modifier of both fights that day once one was let through: 81 % to 20 % and 77 % to 22 % within 2 s; run4264 16:01:09 and 16:09:15.)
        if (awake.FirstOrDefault(m => m.Mods.Contains((int)MonsterMod.Cursed)) is { } curses)
            return (curses, "is Cursed: its blows make all three strike twice as hard");
        // (Two that teleport are beside the character together wherever a hop lands, and one alone can be got away from: Talic and Korlic so, 95 % to dead within 2 s with full mana;
        // run4268 18:03:43-18:03:45. Talic alone so, the fight before: killed, for three rejuvenation potions in its first 20 s; run4267 17:37:40, 27 December 2026.)
        if (awake.Where(m => m.Mods.Contains((int)MonsterMod.Teleport)).ToList() is { Count: > 1 } hoppers)
            return (hoppers[0], $"teleports, and {(hoppers.Count > 2 ? "both others" : "another")} too: there is no getting away from them together");
        // (An aura strengthens all three, not the one alone. Every one of the five fights with one was lost, the character dead or out within 6 to 90 s; of the four with
        // neither an aura nor a curse, three went on until only Korlic was left: run4258-run4275, 27 December 2026. Which aura it is their states tell.)
        // (Blessed Aim but makes their blows land more often, and they land as often as the game lets any already: an attack rating of 3,484 times 250 % (monlvl.txt's TH(H) at
        // level 87, monstats.txt's A1TH(H)) against a defence of 491 is over the most, 95 in 100; at 2,000 it would still be 87.)
        var auras = awake.Where(m => m.Mods.Contains((int)MonsterMod.AuraEnchanted)).ToList();
        if (auras is [var aura, ..] && !(auras.Count == 1 && awake.Any(m => m.States.Contains(StateId.BlessedAim))))
            return (aura, $"has an aura, which strengthens all three (their states: {string.Join("; ", awake.Select(m => string.Join(" ", m.States)))})");
        // One of these over the three is fought. (With none allowed one roll in 200 passed, by the modifiers of 145 rolls, and none of those did: 100 gold a scroll, 20,000 a
        // fight. With one, one in 40; run4255-4263, 27 December 2026. Talic Extra Fast was upon them again after each hop of 16 to 20, and yet at 21 %, the best try of
        // that day; run4258 14:17:55-14:18:48.)
        var hard = awake.SelectMany(m => Hard.Where(h => m.Mods.Contains((int)h.Mod) && (h.Mod != MonsterMod.ManaBurn || usesMana)).Select(h => (Ancient: m, h.Name))).ToList();
        return hard.Count > 1 ? (hard[0].Ancient, $"is {hard[0].Name}, and {(hard[1].Ancient.Id == hard[0].Ancient.Id ? $"{hard[1].Name} too" : $"another {hard[1].Name}")}") : null;
    }
}
