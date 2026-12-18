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

// The hire of a mercenary (brought back, or a new one, in the hirer's town) as routines: its journeys nested. Split from
// MercenaryService.cs by what it does, the file being over 800 lines.
public sealed partial class MercenaryService
{
    /// <summary>
    /// A mercenary the gold did not reach, seen to again after the sale once she has the most it can cost: the mercenary
    /// is seen to before the sale, which is where her gold comes from (run2612: "Could not resurrect the mercenary at
    /// Kashya (gold 9513)", then 35,846 gold from the sale at Charsi 14 s later, and the ten minutes of no hiring after
    /// the failure ahead of her). Measured against the resurrection's top price (<see cref="ResurrectionCostAtMost()"/>,
    /// above any hire's), not against the gold at the failure: any gain over that sent her back for a try that failed
    /// the same way. Asked only when this visit's hire went without for want of gold (the town visit, Activities.TownVisit, keeps that).
    /// </summary>
    /// <returns>Whether the hire went without for want of gold again (the visit's flag).</returns>
    public async Task<bool> HireWithSaleGoldAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var wantsGold = false;
        await Runner.RunAsync(HireWithSaleGold(ui, w => wantsGold = w), cancellationToken: cancellationToken).ConfigureAwait(false);
        return wantsGold;
    }

    /// <summary><see cref="HireWithSaleGoldAsync"/> as a routine: the hire nested.</summary>
    /// <param name="ui">The visit's panels.</param>
    /// <param name="done">Told whether the hire went without for want of gold again.</param>
    public Routine HireWithSaleGold(GameUi ui, Action<bool> done) => ct => HireWithSaleGoldCore(ui, done, ct);

    private async IAsyncEnumerable<RoutineMark> HireWithSaleGoldCore(GameUi ui, Action<bool> done, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_shops.Purse() < GoldForHim() || Hired())
        {
            done(false);
            yield break;
        }

        NoHireUntil = DateTime.MinValue;
        // (The shop she sold in may still be open.)
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await foreach (var mark in HireMercenary(ui, done)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    /// <summary>
    /// A mercenary when none follows her, of one kind all game long (see <see cref="KindFor"/>; hired in every act's
    /// town before, a new kind each act). A dead one is first resurrected, at any town's hireling NPC, so its gear is
    /// kept; with too little gold for that, gold farming is asked for, and no new one hired over it (that loses the
    /// gear). A new one only at the Act 2 town (Greiz), checked by its aura, up to four from his list.
    /// </summary>
    /// <returns>
    /// True when it left her without a mercenary for want of gold (too little for any, or the resurrection not paid for):
    /// the visit's sale may bring it (<see cref="HireWithSaleGoldAsync"/>).
    /// </returns>
    public async Task<bool> HireMercenaryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var wantsGold = false;
        await Runner.RunAsync(HireMercenary(ui, w => wantsGold = w), cancellationToken: cancellationToken).ConfigureAwait(false);
        return wantsGold;
    }

    /// <summary>Runs the hire's routine for <see cref="HireMercenaryAsync"/>; the one from DI shares the panel's tree.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private RoutineRunner? _runner;

    /// <summary><see cref="HireMercenaryAsync"/> as a routine: the journey to the hirer's town nested.</summary>
    /// <param name="ui">The visit's panels.</param>
    /// <param name="done">Told whether it left her without a mercenary for want of gold.</param>
    public Routine HireMercenary(GameUi ui, Action<bool> done) => ct => HireMercenaryCore(ui, done, ct);

    private async IAsyncEnumerable<RoutineMark> HireMercenaryCore(GameUi ui, Action<bool> done, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (her, difficulty) = (_roles.Player.Player().Name, _roles.Act.Act.Difficulty);
        // (Only a death is taken from the record: it is kept in town, so one who died in the field before the bot was started
        // anew still reads alive there, and he was looked for as one to hire, the gold his resurrection costs not asked after.)
        if (State.MercenaryDead is null && Deaths?.WasDead(her, difficulty) == true)
            State.MercenaryDead = true;
        if (State.MercenaryDead == true)
            Deaths?.Died(her, difficulty, State.MercenaryDiedAt ?? UtcNow);
        try
        {
            await foreach (var mark in SeeToMercenary(ui, done, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        finally
        {
            if (State.MercenaryDead is { } dead)
                Deaths?.Keep(her, difficulty, dead);
        }
    }

    private async IAsyncEnumerable<RoutineMark> SeeToMercenary(GameUi ui, Action<bool> done, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var kind = KindFor(_roles.Player.Player().Class, _roles.Act.Act.Difficulty);
        var total = inventory.Gold + inventory.StashGold.Sum();
        // Whether one follows her, looked for up to 5 s: just in a game (or in town), a living one is not read at once
        // (one was "resurrected" at Tyrael beside her, who resurrects none; taken for gone, he would have been replaced).
        var hired = await HiredSettledAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var mercenaryWantsGold = false;
        // One the field showed of another kind: swapped for the next of Greiz's list (one a visit, judged again in the
        // field), up to four tries, with 10,000 gold or more.
        // Never one who wears gear: a new one comes bare, and his armour, helm and polearm were bought again each time
        // (a 106,496 Gothic Plate among them; 284,603 gold on mercenary gear in one day). His aura matters far less.
        var geared = inventory.Items.Any(i => i.Location == ItemLocation.Mercenary);
        // (Stage 46: the hirer of her plan's town: Greiz in Lut Gholein for every build before, Kashya for an Act 1 Rogue.)
        var hireIn = _profiles.For(_roles.Player.Player().Class).Mercenary.HireIn;
        var hirer = Hireling(hireIn) ?? MonsterId.Greiz;
        var hirerAct = hireIn.GetAct();
        var swap = hired && State.RightMercenaryKind == false && !geared && State.NextHireEntry < 4 && total >= 10_000 && _waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act);
        if (!hired && (State.MercenaryDead ?? geared) && !WorthBringingBack(total))
        {
            State.MercenaryDead = true;
            Log(_logger, $"The mercenary stays dead for now: he lived less than {WorthALife.TotalMinutes:0} minutes the last time, and bringing him back costs up to {ResurrectionCostAtMost():N0} of her {total:N0} gold.");
            done(false);
            yield break;
        }

        if (!hired && total < 3_000)
        {
            // Too little gold for any mercenary: gold farmed for one (she fought Act 4 alone for hours at 2,835).
            mercenaryWantsGold = true;
            _funds.Request(Math.Max(3_000, ResurrectionCostAtMost()), ForHire);
            done(mercenaryWantsGold);
            yield break;
        }
        // Known dead (or, before anything was seen of him, his gear is still there), and less than his resurrection can
        // cost: not asked again before the gold is there (a walk to the hireling and his menu, 30 s of each farming
        // round, for "you do not have enough gold").
        if (WaitsForGold(hired, State.MercenaryDead ?? geared, total, GoldForHim()))
        {
            State.MercenaryDead = true;
            if (GoldForHim() is var both && total >= ResurrectionCostAtMost())
                Log(_logger, $"The mercenary waits: of her {total:N0} gold {both - ResurrectionCostAtMost():N0} are kept for her own weapon or armour first.");
            _funds.Request(GoldForHim(), ForResurrection);
            done(true);
            yield break;
        }

        if ((hired && !swap) || UtcNow < NoHireUntil)
        {
            done(mercenaryWantsGold);
            yield break;
        }
        if (swap)
            Log(_logger, $"The mercenary is not {kind}: {hirer}'s entry {State.NextHireEntry + 1} instead.");

        var home = _roles.Town;
        if (Hireling(home) is null && !_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
        {
            done(mercenaryWantsGold);
            yield break;
        }
        try
        {
            // Act 4's town hires none out, but Tyrael brings one back: asked first, there (the trip to Lut Gholein and back
            // is two loads, half a minute).
            if (!swap && Hireling(home) is null && (State.MercenaryDead ?? geared))
            {
                if (await ResurrectAsync(ui, TownNpcs.Of(home)!.Reviver, [1, 0], cancellationToken).ConfigureAwait(false) == Revival.Back)
                {
                    done(mercenaryWantsGold);
                    yield break;
                }
                // (Once a visit: one failure, whatever it was, had every later visit go round by Lut Gholein until the bot started anew.)
                Log(_logger, "Tyrael did not bring the mercenary back.");
            }

            // A town with no hireling: Lut Gholein's
            // Greiz, for the resurrection first (a dead one was replaced there at once, his gear lost).
            // (Stage 46: the plan's town, Lut Gholein for every build before.)
            if (Hireling(home) is null || (swap && home != hireIn))
            {
                Log(_logger, swap ? $"To {TownWords(hireIn)} for another {kind} one." : $"No mercenary: to {TownWords(hireIn)}, to bring him back or hire one.");
                await foreach (var mark in Journeys.To(_traveler.Value, hireIn)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            // A dead one brought back, its gear with it: the menu's second option is Resurrect when one is dead, else
            // Hire (which opens the list: none dead).
            if (!swap && Hireling(_roles.Town) is { } here)
            {
                var revival = await ResurrectAsync(ui, here, [1], cancellationToken).ConfigureAwait(false);
                if (revival == Revival.Back)
                {
                    done(mercenaryWantsGold);
                    yield break;
                }
                if (revival == Revival.NoneDead)
                {
                    State.MercenaryDead = false;
                }
                else
                {
                    var purse = _reader.ReadInventory();
                    (State.MercenaryDead, mercenaryWantsGold) = (true, true);
                    _roles.Proof.Failure($"Could not resurrect the mercenary at {here} (gold {purse.Gold}): not hiring a new one over it.");
                    _funds.Request(GoldForHim(), ForResurrection);
                    NoHireUntil = UtcNow.AddMinutes(10);
                    done(mercenaryWantsGold);
                    yield break;
                }
            }

            // A new one: before Act 2, the first of the town's list (Kashya's rogues); else of the class's kind, from Greiz.
            // (Stage 46: before the plan's act, the first of the town's list; else from the plan's hirer.)
            if (_roles.Town != hireIn)
            {
                if (!_waypoints.HasBeenInAct(hirerAct, _roles.Act.Act.Act))
                {
                    await _gold.WithdrawGoldAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await HireFirstAsync(Hireling(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false);
                    done(mercenaryWantsGold);
                    yield break;
                }

                await foreach (var mark in Journeys.To(_traveler.Value, hireIn)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            // All the gold on her for a new one (what is left over 25,000 goes back at the visit's end).
            await _gold.WithdrawGoldAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);

            // One hire: the list's next entry (the first for one that died unbought); its kind judged in the field.
            var entry = swap ? State.NextHireEntry : 0;
            if (await _shops.ChooseOptionByKeysAsync(hirer, ListOpen, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                for (var i = 0; i < entry; i++)
                {
                    _input.PressKey(VirtualKeys.Down);
                    // (The entry lit is in no flag the reader has: the frames the game takes a key in.)
                    await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.HireMercenary", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await ConfirmAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Hired())
            {
                State.NextHireEntry = entry + 1;
                State.MercenaryDead = false;
                (State.RightMercenaryKind, State.MercenaryBesideSince) = (null, DateTime.MaxValue);
                Log(_logger, $"Hired a mercenary at {hirer} (the list's entry {entry + 1}); whether he is {kind} shows out of town.");
                _roles.Proof.Proof("hired a mercenary");
                MercenaryBought();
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
                await _traveler.Value.TravelToAsync(home, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        done(mercenaryWantsGold);
        yield break;
    }
}
