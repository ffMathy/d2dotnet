using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// The hire of a mercenary (brought back, or a new one, in the hirer's town) its journeys awaited. Split from
// MercenaryService.cs by what it does, the file being over 800 lines.
public sealed partial class MercenaryService
{
    /// <summary>
    /// A mercenary the gold did not reach, seen to again after the sale once the character has the most it can cost: the mercenary
    /// is seen to before the sale, which is where their gold comes from (run2612: "Could not resurrect the mercenary at
    /// Kashya (gold 9513)", then 35,846 gold from the sale at Charsi 14 s later, and the ten minutes of no hiring after
    /// the failure ahead of them). Measured against the resurrection's top price (<see cref="ResurrectionCostAtMost()"/>,
    /// above any hire's), not against the gold at the failure: any gain over that sent them back for a try that failed
    /// the same way. Asked only when this visit's hire went without for want of gold (the town visit, Activities.TownVisit, keeps that).
    /// </summary>
    /// <returns>Whether the hire went without for want of gold again (the visit's flag).</returns>
    internal async Task<bool> HireWithSaleGoldAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        return await HireWithSaleGoldCore(ui, cancellationToken).ConfigureAwait(false);
    }

    // Asks for the gold of two lives of theirs, when the way to the boss was not won without them and it is not there; false: not so.
    private bool AsksForTwo(int total)
    {
        if (ForTwo() is not { } two || total >= two)
            return false;
        Log(_logger, $"The way to the boss was not won without the mercenary in {State.TriesMissed} tries: {two:N0} gold is farmed for, one life of theirs for the way and one for the boss.");
        _funds.Request(two, ForResurrection);
        return true;
    }

    private async Task<bool> HireWithSaleGoldCore(GameUi ui, CancellationToken cancellationToken)
    {
        // (Still too little: asked once more after the visit's next sale.)
        if (_askedForBoss)
            BossNext(_bossIn);
        if (_shops.Purse() < GoldForThem() || Hired())
            return _askedForBoss && !Hired();

        _askedForBoss = false;

        NoHireUntil = DateTime.MinValue;
        // (The shop the character sold in may still be open.)
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return await HireMercenaryCore(ui, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A mercenary when none follows them, of one kind all game long (see <see cref="KindFor"/>; hired in every act's
    /// town before, a new kind each act). A dead one is first resurrected, at any town's hireling NPC, so its gear is
    /// kept; with too little gold for that, gold farming is asked for, and no new one hired over it (that loses the
    /// gear). A new one only at the Act 2 town (Greiz), checked by its aura, up to four from their list.
    /// </summary>
    /// <returns>
    /// True when it left them without a mercenary for want of gold (too little for any, or the resurrection not paid for):
    /// the visit's sale may bring it (<see cref="HireWithSaleGoldAsync"/>).
    /// </returns>
    internal async Task<bool> HireMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        return await HireMercenaryCore(ui, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private StepScope? _steps;

    // The quest their hireling waits for before hiring any out (TownNpcs.HiresAfter), once their menu has shown none to hire.
    private QuestId? _hiresAfter;

    private bool Done(QuestId quest) => (_reader.ReadQuests().GetValueOrDefault(quest) & QuestStatus.RewardGranted) != 0;

    private async Task<bool> HireMercenaryCore(GameUi ui, CancellationToken cancellationToken)
    {
        LastLife(); // (noted as they are found dead)
        return await SeeToMercenary(ui, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> SeeToMercenary(GameUi ui, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var kind = KindFor(_roles.Player.Player().Class, _roles.Act.Act.Difficulty);
        var total = inventory.Gold + inventory.StashGold.Sum();
        // Whether one follows them, looked for up to 5 s: just in a game (or in town), a living one is not read at once
        // (one was "resurrected" at Tyrael beside them, who resurrects none; taken for gone, they would have been replaced).
        var hired = await HiredSettledAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Their hireling's menu showed neither Resurrect nor Hire before their quest was done: none to bring back, none to hire.)
        if (!hired && _hiresAfter is { } quest && !Done(quest))
            return false;
        _hiresAfter = null;
        var mercenaryWantsGold = false;
        // (Nobody follows after the wait for them, and what they wore is still theirs: dead, though last seen alive. Fallen in the same seconds as the character
        // at Travincal, they were asked for at Asheara's with 33,744 gold of 37,800, twice, 45 s; run4218 04:37:43-04:38:28, 27 December 2026.)
        var dead = State.MercenaryDead == true || inventory.Items.Any(i => i.Location == ItemLocation.Mercenary);
        // One the field showed of another kind: swapped for the next of Greiz's list (one a visit, judged again in the
        // field), up to four tries, with 10,000 gold or more.
        // Never one who wears gear without taking it off first: a new one came bare, and their armour, helm and polearm were bought
        // again each time (a 106,496 Gothic Plate among them; 284,603 gold on mercenary gear in one day).
        var geared = inventory.Items.Any(i => i.Location == ItemLocation.Mercenary);
        // (Stage 46: the hirer of their plan's town: Greiz in Lut Gholein for every build before, Kashya for an Act 1 Rogue.)
        var hireIn = _profiles.For(_roles.Player.Player().Class).Mercenary.HireIn;
        var hirer = Hireling(hireIn) ?? MonsterId.Greiz;
        var hirerAct = hireIn.GetAct();
        // (Except one of another act's hirelings: their helm and armour come off first, and the new one wears them again; kept
        // for their gear, Sereth's Act 1 Rogue followed them through Act 2 and died at every try for Radament, 20 December 2026.)
        var otherAct = hired && HirelingOf(kind) is { } wanted
                       && Living() is { } follows && follows.Class != wanted;
        CheckMercenaryKind();
        // (A geared one of the wrong kind of their plan's own hirelings too, their gear taken off first and worn again by the next:
        // Sereth's Act 2 Guard was a Defiance one, never swapped for their plan's Blessed Aim as they wore gear, while their attack
        // rating of 81 at level 26 missed the Chaos Sanctuary's monsters; "not Act2Offensive (states Defiance ...)" four times,
        // run3763-3765, 21 December 2026. The guides' Act 2 mercenary for a bow or javelin Amazon: Icy Veins' Bowazon,
        // Blessed Aim or Might; maxroll.gg's Amazon levelling guide.)
        var wrongKind = geared && HirelingOf(kind) is not null;
        var swap = hired && KnownKind() == false && (!geared || otherAct || wrongKind) && State.NextHireEntry < 4 && UtcNow >= NoneOfTheKindUntil && total >= SwapGold() && _waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act);
        // (One far below the character is swapped too, in whatever town has a hireling before their plan's act is reached: Aldren's Rogue,
        // the reward of Blood Raven's quest, was level 2 with 26 life in Jail Level 3, dead within a minute of each of a dozen
        // resurrections, with 7,800 gold there; run3948 20:05:52, 23 December 2026. A new one comes near the character's level.)
        var level = _roles.Player.Player().Level;
        var inPlansAct = _waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act);
        var outgrown = !swap && hired && IsOutgrown(State.LastLevel, level) && (_outgrownAt == 0 || IsOutgrown(_outgrownAt, level)) && total >= SwapGold()
                       && (inPlansAct || Hireling(_roles.Town) is not null);
        swap |= outgrown;
        if (!hired && (State.MercenaryDead ?? geared) && !WorthBringingBack(total))
        {
            State.MercenaryDead = true;
            if (State.KeptForImmune && !State.NeededAgainstImmunes)
                Log(_logger, $"The mercenary stays dead for now: their price ({ResurrectionCostAtMost():N0} gold at most, of {total:N0}) is kept for a boss that only they can hurt.");
            else
                Log(_logger, $"The mercenary stays dead for now: {(LastLife() is { Died: not null } ? "they lived less than" : "no life of theirs is known of")} {WorthALife.TotalMinutes:0} minutes{(LastLife() is { Died: not null } ? " the last time" : "")}, and bringing them back costs up to {ResurrectionCostAtMost():N0} of the character's {total:N0} gold.");
            return AsksForTwo(total) || _askedForBoss;
        }

        // (One who died is brought back for their own price, at level 6 some 270 gold, not for a new one's: Osmund, with 573 gold,
        // went back to Treehead's pack without them; run3899 08:08:50, 23 December 2026.)
        if (!hired && !(State.MercenaryDead ?? geared) && total < 3_000)
        {
            // Too little gold for any mercenary: gold farmed for one (the character fought Act 4 alone for hours at 2,835).
            mercenaryWantsGold = true;
            _funds.Request(Math.Max(3_000, ResurrectionCostAtMost()), ForHire);
            return mercenaryWantsGold;
        }
        // Known dead (or, before anything was seen of them, their gear is still there), and less than their resurrection can
        // cost: not asked again before the gold is there (a walk to the hireling and their menu, 30 s of each farming
        // round, for "you do not have enough gold").
        if (WaitsForGold(hired, dead, total, GoldForThem()))
        {
            State.MercenaryDead = true;
            // (Nothing is farmed for one whom the boss here kills at once: 42,180 gold and an hour of farming for each life of 20 to 90 seconds among the High
            // Council of Hell, nine tries long, none of its members dead with their help; run4233 08:06:55, 27 December 2026.)
            if (FellAtOnceHere())
            {
                Log(_logger, $"The mercenary stays dead: they fell within {TooShortALife.TotalMinutes:0} minutes the last time in this act, and {GoldForThem():N0} gold is not farmed for another such life; with it there, they are brought back.");
                return true;
            }

            // (Wanted for the boss since a visit that could not pay them, they came here at each of the next, past the gold for two: nine ways lost one after another;
            // run4683 14:21:02-14:27:15, 2 January 2027.)
            if (AsksForTwo(total))
                return true;

            if (NotWorthFarming())
            {
                Log(_logger, $"The mercenary stays dead: no life of {WorthALife.TotalMinutes:0} minutes of theirs is known in this act, and {GoldForThem():N0} gold is not farmed for a shorter one; with as much again there, they are brought back.");
                // (Asked again after the visit's sale: 67,000 gold came in from it four seconds after this was said, and Kessra went out without them all the same, the way
                // into the Maggot Lair then held by three immune to lightning; run4438 14:59:19-15:00:46, 29 December 2026.)
                return true;
            }

            if (total >= ResurrectionCostAtMost())
                Log(_logger, $"The mercenary waits: they cost up to {ResurrectionCostAtMost():N0}, and of the character's {total:N0} gold {UpkeepKept():N0} are kept for repairs and potions"
                    + $"{(KeptForGear() is > 0 and var gear ? $" and {gear:N0} for a weapon or armour of their own" : "")}.");
            _funds.Request(GoldForThem(), ForResurrection);
            return true;
        }

        if ((hired && !swap) || UtcNow < NoHireUntil)
        {
            return mercenaryWantsGold;
        }
        if (outgrown)
        {
            _outgrownAt = level;
            Log(_logger, $"The mercenary is level {State.LastLevel}, the character level {level}: another hired instead.");
        }
        else if (swap)
            Log(_logger, $"The mercenary is not {kind}: {hirer}'s entry {State.NextHireEntry + 1} instead.");
        var again = false;
        var home = _roles.Town;
        if (Hireling(home) is null && !_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
        {
            return mercenaryWantsGold;
        }
        try
        {
            // The list looked at before a piece of gear comes off: with none of the kind on it, the one there is stays as they are. (Greiz had no
            // Might: things parked in the stash, a Voulge, armour and helm taken off, put on and carried again, 22 s of a visit for
            // nothing; run4128 00:55:27-49, 26 December 2026.)
            if (swap && geared && !outgrown && !await ListsTheKindAsync(hireIn, hirer, kind, cancellationToken).ConfigureAwait(false))
                return mercenaryWantsGold;

            // Their gear kept for the next one: room made for it in their bag first, what the character carries parked in the stash meanwhile
            // (carried again once the new one wears it), never dropped. (The swap at 00:03:21, run3757, 21 December 2026, had no
            // room for their Studded Leather and Helm: "put down, to be picked up again" on the town's ground.)
            if (swap && geared && !await _roles.Bus.InvokeAsync<bool>(new ParkInStash([.. inventory.Items.Where(i => i.Location == ItemLocation.Mercenary)], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false))
            {
                Log(_logger, "Another mercenary is wanted, but the bag has no room for the gear of this one even with the stash's help: kept as they are.");
                return mercenaryWantsGold;
            }

            if (swap && geared && !await StripMercenaryAsync(ui, cancellationToken).ConfigureAwait(false))
                return mercenaryWantsGold;

            // Act 4's town hires none out, but Tyrael brings one back: asked first, there (the trip to Lut Gholein and back
            // is two loads, half a minute).
            if (!swap && Hireling(home) is null && (State.MercenaryDead ?? geared))
            {
                if (await ResurrectAsync(ui, TownNpcs.Of(home)!.Reviver, [1, 0], cancellationToken).ConfigureAwait(false) == Revival.Back)
                {
                    return mercenaryWantsGold;
                }
                // (Once a visit: one failure, whatever it was, had every later visit go round by Lut Gholein until the bot started anew.)
                Log(_logger, "Tyrael did not bring the mercenary back.");
            }

            // A town with no hireling: Lut Gholein's
            // Greiz, for the resurrection first (a dead one was replaced there at once, their gear lost).
            // (Stage 46: the plan's town, Lut Gholein for every build before.)
            if (_roles.Town != hireIn && (Hireling(home) is null || (swap && inPlansAct)))
            {
                Log(_logger, swap ? $"To {TownWords(hireIn)} for another {kind} one." : $"No mercenary: to {TownWords(hireIn)}, to bring them back or hire one.");
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(hireIn), cancellationToken).ConfigureAwait(false);
            }

            // A dead one brought back, its gear with it: the menu's second option is Resurrect when one is dead, else
            // Hire (which opens the list: none dead).
            if (!swap && Hireling(_roles.Town) is { } here)
            {
                // (Before it: a resurrection has their kind judged anew in the field, and it is the same mercenary.)
                var wrong = KnownKind() == false;
                var revival = await ResurrectAsync(ui, here, [1], cancellationToken).ConfigureAwait(false);
                if (revival == Revival.Back)
                {
                    // One of the wrong kind, back with their gear: swapped now, not at a next visit that finds them alive. (Thornwyn's
                    // Act 1 Rogue was dead at every visit and brought back each time, run3853-3857, 22 December 2026. Asked anew
                    // with them beside the character, so no second resurrection: the gold and the kind decide, as for one who lives.)
                    if (!wrong)
                        return mercenaryWantsGold;
                    State.RightMercenaryKind = false;
                    return await SeeToMercenary(ui, cancellationToken).ConfigureAwait(false);
                }
                if (revival == Revival.NoneDead)
                {
                    State.MercenaryDead = false;
                }
                else if (TownNpcs.HiresAfter(here) is { } first && !Done(first))
                {
                    // Neither Resurrect nor Hire in the menu before the quest that opens it: none was ever hired here, so
                    // none is dead. (Taken for dead, a new Barbarian's never-hired mercenary sent them out of the Burial
                    // Grounds for Kashya at every try, 28 tries in an hour, run3657 20:23:08, 19 December 2026.)
                    (State.MercenaryDead, _hiresAfter) = (false, first);
                    Log(_logger, $"{here} hires out no mercenary before {first} is done: none for now.");
                    return false;
                }
                else
                {
                    var purse = _reader.ReadInventory();
                    (State.MercenaryDead, mercenaryWantsGold) = (true, true);
                    _roles.Proof.Failure($"Could not resurrect the mercenary at {here} (gold {purse.Gold}): not hiring a new one over it.");
                    _funds.Request(GoldForThem(), ForResurrection);
                    NoHireUntil = UtcNow.AddMinutes(10);
                    return mercenaryWantsGold;
                }
            }

            // A new one: before Act 2, the first of the town's list (Kashya's rogues); else of the class's kind, from Greiz.
            // (Stage 46: before the plan's act, the first of the town's list; else from the plan's hirer.)
            if (_roles.Town != hireIn)
            {
                if (!_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
                {
                    await _roles.Bus.InvokeAsync(new WithdrawGold(), cancellationToken).ConfigureAwait(false);
                    await HireFirstAsync(Hireling(_roles.Town), over: swap, cancellationToken: cancellationToken).ConfigureAwait(false);
                    return mercenaryWantsGold;
                }

                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(hireIn), cancellationToken).ConfigureAwait(false);
            }

            // All the gold on them for a new one (what is left over 25,000 goes back at the visit's end).
            await _roles.Bus.InvokeAsync(new WithdrawGold(), cancellationToken).ConfigureAwait(false);

            var goldBefore = _shops.Purse();
            var before = Living()?.Id;
            // One hire: the list's next entry (the first for one that died unbought); their kind judged as they stand there.
            var entry = swap && !outgrown ? State.NextHireEntry : 0;
            if (await _shops.ChooseOptionByKeysAsync(hirer, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                // The entry of the kind wanted, by the skill each names; none of it there: the one the character has is kept, the gold too.
                if (EntryOf(kind, hirer) is >= 0 and var at)
                    entry = at;
                else if (swap)
                {
                    NoneOfTheKindUntil = UtcNow + AnotherListAfter;
                    return mercenaryWantsGold;
                }

                for (var i = 0; i < entry; i++)
                {
                    _input.PressKey(VirtualKeys.Down);
                    // (The entry lit is in no flag the reader has: the frames the game takes a key in.)
                    await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.HireMercenary", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await ConfirmAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            // (At a swap the one of before stands there whether the hire went or not: only the gold paid tells, which goes down a
            // moment after, as at a resurrection.)
            if (swap)
                await WaitAsync(() => _shops.Purse() < goldBefore, 1, cancellationToken).ConfigureAwait(false);
            if (await WaitAsync(() => Living() is { } now && now.Id != before, 1, cancellationToken).ConfigureAwait(false) && (!swap || _shops.Purse() < goldBefore))
            {
                State.NextHireEntry = entry + 1;
                State.MercenaryDead = false;
                (State.RightMercenaryKind, _newlyHired) = (null, true);
                Log(_logger, $"Hired a mercenary at {hirer} (the list's entry {entry + 1}) for {goldBefore - _shops.Purse():N0} gold.");
                _roles.Proof.Proof("hired a mercenary");
                MercenaryBought();
                await WaitAsync(() =>
                {
                    CheckMercenaryKind();
                    return State.RightMercenaryKind is not null;
                }, 1, cancellationToken).ConfigureAwait(false);
                again = State.RightMercenaryKind == false;
            }
            else
            {
                _roles.Proof.Failure($"Could not hire a mercenary at {hirer} (gold {_reader.ReadInventory().Gold}).");
                NoHireUntil = UtcNow.AddMinutes(20);
                _funds.Request(Math.Max(3_000, ResurrectionCostAtMost()), ForHire);
            }
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_roles.Town != home)
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(home), cancellationToken).ConfigureAwait(false);
        }

        // Not of the kind: the list's next one at once, while they still wear nothing (up to four tries, and the gold for it).
        return again ? await SeeToMercenary(ui, cancellationToken).ConfigureAwait(false) : mercenaryWantsGold;
    }

    // Where the open list names the skill of the kind wanted; -1: nowhere.
    private int EntryOf(MercenaryKind kind, MonsterId hirer)
    {
        var texts = HireListTexts();
        var offered = HireList.Entries(texts);
        var skill = HireList.SkillOf(kind, _roles.Act.Act.Difficulty);
        Log(_logger, offered.Count > 0 ? $"{hirer}'s list: {string.Join(", ", offered)}; wanted: {skill}."
            : $"{hirer}'s list names no skill the character knows: {string.Join(" | ", texts.Take(60).Select(t => $"{t.Path}: \"{t.Text.ReplaceLineEndings(" ")}\""))}.");
        return offered.ToList().IndexOf(skill);
    }

    // Whether the hirer has one of the kind, asked with nothing taken off yet; none: not asked again for a while.
    private async Task<bool> ListsTheKindAsync(AreaId hireIn, MonsterId hirer, MercenaryKind kind, CancellationToken cancellationToken)
    {
        if (_roles.Town != hireIn)
        {
            Log(_logger, $"To {TownWords(hireIn)} for another {kind} one.");
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(hireIn), cancellationToken).ConfigureAwait(false);
        }

        // (Their menu did not open: kept as they are, asked at the next visit.)
        if (!await _shops.ChooseOptionByKeysAsync(hirer, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        var listed = EntryOf(kind, hirer) >= 0;
        if (!listed)
            NoneOfTheKindUntil = UtcNow + AnotherListAfter;
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return listed;
    }
}
