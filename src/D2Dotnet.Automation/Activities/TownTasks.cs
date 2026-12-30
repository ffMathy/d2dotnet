using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Quests.Act3;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using static D2Dotnet.Automation.Activities.ChoresTask;
using Names = D2Dotnet.Automation.Town.TownTaskNames;

namespace D2Dotnet.Automation.Activities;

// Stage 37 of the architecture's migration: the town visit is the library's Activities.TownRoutine, and its tasks are these, each
// wrapping a TownChores method then (or the call TownChores.Run made: the stash's, the cube's, the shop's), with the
// conditions the old Run asked before a call as the task's ShouldRun. TownChores' statics became the tasks' state: when no
// repair is tried again and the gold the character had when one last failed (RepairTask), when no hire is tried again
// (HireMercenaryTask), the game the shops were last looked over in (InspectShopsTask) and when the next base hunt may be
// (HuntBasesTask), all as long-lived as the bot (the statics' process); the mercenary's kind and death are the routine's
// TownVisitState. One TownChores was made per visit (its _mercenaryWantsGold the visit's, as before), with the GameUi
// the caller gave, as the six callers of new TownChores(...).Run() did; the tasks reached it through Current.
// Stage 38: the tasks of the town's services call them (Bot.Shops, Restock, Stash, Gold, Repairs, Identifier, Cube and
// CubeUpgrades, the library's Town), clicking through the visit's GameUi where the old methods clicked through theirs.
// Stage 39: the runewords are made by the library's RunewordCrafter (Bot.RunewordCrafter); the HireMercenary,
// InspectShops and HuntBases tasks' state is the MercenaryService's and the BaseHunter's (the tasks forward to it).
// Stage 69 (step 18): moved from the SampleBot, verbatim but for whom the tasks call: the services (TownTaskRoles), not the
// Bot. Step 19: the chores TownChores still held are services too (Items.GearWearer and InventoryPacker, Town.GearShopper,
// BeltStocker, TownSeller and TownVisitEnds), so a visit has no chores of its own, only the panels it clicks through. The
// tasks' own views of the services' state (NoRepairUntil, FailedWithGold, NoHireUntil, LookedOverIn, NextHunt) were read by
// none and are gone; whether the visit's hire went without for want of gold is the TownVisit's (was TownChores').

/// <summary>One visit to town under way: the panels it clicks through.</summary>
public sealed class TownVisit
{
    internal TownVisit(GameUi ui) => Ui = ui;

    /// <summary>The panels the visit clicks through.</summary>
    public GameUi Ui { get; }

    // This visit's HireMercenary left them without a mercenary for want of gold (too little for any, or the resurrection
    // not paid for): the visit's sale may bring it.
    internal bool MercenaryWantsGold { get; set; }
}

/// <summary>A town task that runs a TownChores call (or one TownChores.Run made) of the visit under way.</summary>
internal class ChoresTask(TownTasks town, string name, Func<TownVisit, CancellationToken, Task<TownTaskResult>> run, Func<TownVisit, bool>? when = null,
    string? why = null, string? whyNot = null) : ITownTask
{
    public string Name => name;

    public bool ShouldRun(TownContext context, out string reason)
    {
        if (when is null)
        {
            reason = why ?? "every visit";
            return true;
        }

        var runs = when(town.Current);
        reason = runs ? why ?? "needed" : whyNot ?? "not needed";
        return runs;
    }

    // (Stage 64: asynchronous, as the library's ITownTask is; the chores that click are awaited.)
    public Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default) => run(town.Current, cancellationToken);

    /// <summary>A run that changes nothing the steps after it look at.</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Do(Action<TownVisit> action) => (v, _) =>
    {
        action(v);
        return Task.FromResult(TownTaskResult.Done);
    };

    /// <summary>A run that changes nothing the steps after it look at, awaited.</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Do(Func<TownVisit, CancellationToken, Task> action) => async (v, cancellationToken) =>
    {
        await action(v, cancellationToken).ConfigureAwait(false);
        return TownTaskResult.Done;
    };

    /// <summary>A run that changed something when <paramref name="action"/> says so (bought, worn, made).</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Changes(Func<TownVisit, bool> action) =>
        (v, _) => Task.FromResult(action(v) ? TownTaskResult.Changed : TownTaskResult.Done);

    /// <summary>A run that changed something when <paramref name="action"/> says so, awaited.</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Changes(Func<TownVisit, CancellationToken, Task<bool>> action) =>
        async (v, cancellationToken) => await action(v, cancellationToken).ConfigureAwait(false) ? TownTaskResult.Changed : TownTaskResult.Done;
}

/// <summary>Repairs at the town's smith (TownChores.Repair); what the last failure left is the <see cref="RepairService"/>'s.</summary>
internal sealed class RepairTask(TownTasks town, Wolverine.IMessageBus bus)
    : ChoresTask(town, Names.Repair, Do((_, cancellationToken) => bus.InvokeAsync(new RepairGear(), cancellationToken)));

/// <summary>
/// The mercenary hired, or brought back (TownChores.HireMercenary): one when none follows them, of one kind all game long.
/// When a failed hire is tried again is the <see cref="MercenaryService"/>'s.
/// </summary>
internal sealed class HireMercenaryTask(TownTasks town, Wolverine.IMessageBus bus)
    : ChoresTask(town, Names.HireMercenary, Do(async (v, cancellationToken) => v.MercenaryWantsGold = await bus.InvokeAsync<bool>(new HireMercenary(), cancellationToken).ConfigureAwait(false)));

/// <summary>A mercenary the gold did not reach, seen to again after the sale once the character has the most it can cost (TownChores.HireWithSaleGold).</summary>
internal sealed class HireWithSaleGoldTask(TownTasks town, Wolverine.IMessageBus bus)
    : ChoresTask(town, Names.HireWithSaleGold, Changes(async (v, cancellationToken) =>
    {
        if (!v.MercenaryWantsGold)
            return false;
        v.MercenaryWantsGold = false;
        v.MercenaryWantsGold = await bus.InvokeAsync<bool>(new HireWithSaleGold(), cancellationToken).ConfigureAwait(false);
        return !v.MercenaryWantsGold;
    }));

/// <summary>
/// The shops looked over for something better to wear (TownChores.InspectShops), once a game (which game is the
/// <see cref="Items.BaseHunter"/>'s).
/// </summary>
internal sealed class InspectShopsTask(TownTasks town, Wolverine.IMessageBus bus)
    : ChoresTask(town, Names.InspectShops, Changes((_, cancellationToken) => bus.InvokeAsync<bool>(new Items.InspectShops(), cancellationToken)));

/// <summary>
/// Every reached town's shops looked over for a runeword's base (TownChores.HuntBases), every 30 minutes (since when is the
/// <see cref="Items.BaseHunter"/>'s).
/// </summary>
internal sealed class HuntBasesTask(TownTasks town, Wolverine.IMessageBus bus)
    : ChoresTask(town, Names.HuntBases, Changes((_, cancellationToken) => bus.InvokeAsync<bool>(new Items.HuntBases(), cancellationToken)));

/// <summary>
/// The tasks of a town visit, in the order the profiles were made for, and the <see cref="TownRoutine"/> that runs them; a
/// visit is made through <see cref="VisitAsync"/>.
/// </summary>
// (Stage 69, step 13: the town's ITownVisits, the visit the town trips ask; since 18 December 2026 the command VisitTown.)
public sealed class TownTasks
{

    private TownVisit? _visit;

    /// <summary>The town visit's tasks over <paramref name="roles"/>.</summary>
    /// <param name="roles">The services the tasks call.</param>
    /// <param name="reporter">Shows each step's reason while it runs.</param>
    /// <param name="state">What the visits keep between them (the mercenary's kind, whether they are dead).</param>
    public TownTasks(TownTaskRoles roles, IActivityReporter reporter, TownVisitState state)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(state);
        All =
        [
            new ChoresTask(this, Names.PickUpCorpse, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new PickUpCorpseInTown(), cancellationToken)), _ => roles.Ends.CorpseInTown,
                "their corpse lies in town", "no corpse of theirs in town"),
            new ChoresTask(this, Names.LogCarried, Do(_ => roles.Packer.LogCarried())),
            new ChoresTask(this, Names.RecoverQuestItems, Do((_, cancellationToken) => roles.Loot.RecoverQuestItemsAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.LogMakeableRunewords, Do(_ =>
            {
                roles.Runewords.LogMakeable();
                roles.Ends.RefreshWishes();
            })),
            new ChoresTask(this, Names.Identify, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new IdentifyItems(), cancellationToken))),
            new ChoresTask(this, Names.TakeStashedUpgrades, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new TakeStashedUpgrades(), cancellationToken))),
            // (Khalim's Will still in hand once the orb is smashed: their own weapon back, the one remembered, after the forge as
            // after the orb; stage 69, step 15: the library's QuestWeapons.)
            new ChoresTask(this, Names.WearOldWeapon, Do((_, cancellationToken) => roles.Quests.Equipment!.PutBackAsync(cancellationToken: cancellationToken)),
                _ => roles.Quests.Equipment is { } equipment && (equipment.HasOldWeapon || KhalimsWillProgress.OrbSmashed(roles.Quests)),
                "a quest's weapon may still be in their hand: their own again", "no weapon of theirs was taken off for a quest"),
            new RepairTask(this, roles.Bus),
            new ChoresTask(this, Names.WearUpgrades, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new Items.WearUpgrades(), cancellationToken))),
            new ChoresTask(this, Names.WearSetGroup, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new Items.WearSetGroup(), cancellationToken))),
            new ChoresTask(this, Names.GearMercenary, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new GearMercenary(), cancellationToken))),
            new ChoresTask(this, Names.CubeUpgrades, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new UpgradeInCube(), cancellationToken))),
            new ChoresTask(this, Names.StoreTreasures, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new StoreTreasures(), cancellationToken))),
            new ChoresTask(this, Names.ClearBag, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new ClearBag(), cancellationToken))),
            new ChoresTask(this, Names.FreeBeltForHealing, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new FreeBeltForHealing(), cancellationToken))),
            new HireMercenaryTask(this, roles.Bus),
            new ChoresTask(this, Names.RefillBelt, Do((_, cancellationToken) => roles.Bus.InvokeAsync<int>(new Survival.RefillBelt(), cancellationToken))),
            new ChoresTask(this, Names.MergeKeys, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new Items.MergeKeys(), cancellationToken))),
            new ChoresTask(this, Names.Sell, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new SellLoot(), cancellationToken))),
            new ChoresTask(this, Names.IdentifyWhenShort, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new IdentifyItems(), cancellationToken)), v => (v.MercenaryWantsGold || roles.Seller.ShortOfGold()) && roles.Seller.HasFindsToRead(),
                "their gold is short, and finds not identified yet are not sold", "gold enough for potions and their mercenary, or nothing to identify"),
            new ChoresTask(this, Names.SellWhenShort, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new SellLoot(), cancellationToken)), v => (v.MercenaryWantsGold || roles.Seller.ShortOfGold()) && roles.Seller.HasLootToSell(),
                "their gold does not reach for their mercenary or for a belt of potions", "gold enough for potions and their mercenary, or no loot to sell"),
            new ChoresTask(this, Names.CloseDialog, Do((_, cancellationToken) => roles.Dialogs.CloseDialogAsync(cancellationToken: cancellationToken))),
            new HireWithSaleGoldTask(this, roles.Bus),
            new ChoresTask(this, Names.BuyMissingGear, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new BuyMissingGear(), cancellationToken))),
            new ChoresTask(this, Names.BuyBetterWeapon, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new BuyBetterWeapon(), cancellationToken))),
            // (Stage 47: the bow's arrows; the wand for the weapon swap.)
            new ChoresTask(this, Names.Ammunition, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new SeeToAmmunition(), cancellationToken))),
            new ChoresTask(this, Names.WearOnSwap, Changes((_, cancellationToken) => roles.Bus.InvokeAsync<bool>(new Items.WearOnSwap(), cancellationToken))),
            new InspectShopsTask(this, roles.Bus),
            new HuntBasesTask(this, roles.Bus),
            // Runewords their runes make in the bases carried (bought, or found), worn when they are upgrades.
            new ChoresTask(this, Names.MakeRunewords, Changes(async (_, cancellationToken) =>
            {
                var made = await roles.Bus.InvokeAsync<bool>(new Items.MakeRunewords(), cancellationToken).ConfigureAwait(false);
                if (made)
                    roles.Ends.RefreshWishes();
                return made;
            })),
            // Then the crafts of the cube, of what the runewords leave.
            new ChoresTask(this, Names.CraftItems, Changes(async (_, cancellationToken) =>
            {
                var made = roles.Crafter is not null && await roles.Bus.InvokeAsync<bool>(new Items.CraftItems(), cancellationToken).ConfigureAwait(false);
                if (made)
                    roles.Ends.RefreshWishes();
                return made;
            })),
            new ChoresTask(this, Names.BuyPotions, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new BuyPotions(), cancellationToken))),
            new ChoresTask(this, Names.BuyKeys, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new BuyKeys(), cancellationToken))),
            new ChoresTask(this, Names.Gamble, Changes((_, cancellationToken) => roles.Gambler is not null ? roles.Bus.InvokeAsync<bool>(new Gamble(), cancellationToken) : Task.FromResult(false))),
            new ChoresTask(this, Names.IdentifyLeftovers, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new IdentifyLeftovers(), cancellationToken)), _ => roles.Seller.HasLeftoversToIdentify(),
                "items still unidentified (the tome was empty until the scrolls just bought)", "nothing left unidentified"),
            new ChoresTask(this, Names.CubeRejuvenations, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new CubeRejuvenations(), cancellationToken))),
            // (What had no room when it was to be taken back: now that the visit's potions are drunk, cubed or in the belt. Three charms waited so for the next craft to ask for
            // them; run4267 17:53:18, 27 December 2026.)
            new ChoresTask(this, Names.PackInventory, Do(async (_, cancellationToken) =>
            {
                await roles.Bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
                await roles.Bus.InvokeAsync(new CarryBestCharms(), cancellationToken).ConfigureAwait(false);
                await roles.Bus.InvokeAsync(new Items.PackInventory(), cancellationToken).ConfigureAwait(false);
            })),
            new ChoresTask(this, Names.KeepReserve, Do(async (v, cancellationToken) =>
            {
                await roles.Bus.InvokeAsync(new SellForReserve(), cancellationToken).ConfigureAwait(false);
                await roles.Bus.InvokeAsync(new Items.KeepReserve(), cancellationToken).ConfigureAwait(false);
            })),
            new ChoresTask(this, Names.RememberGear, Do(_ => roles.Corpses.RememberGear())),
            new ChoresTask(this, Names.StashGold, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new StashGold(), cancellationToken))),
            new ChoresTask(this, Names.AnnounceQuickVisit, Do(_ => roles.Ends.AnnounceQuickVisit())),
            new ChoresTask(this, Names.RepairBroken, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new RepairGear(), cancellationToken)), _ => roles.Wearer.WearsRepairable() || roles.Wearer.ThrowsLeft() < 0.5,
                "something the character wears is broken, or half their throws are gone", "nothing the character wears is broken and repairable, and their throws are not half gone"),
            new ChoresTask(this, Names.ReplaceBroken, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new Items.WearUpgrades(), cancellationToken)), _ => roles.Wearer.WearsBroken() || roles.Wearer.ThrowsLeft() <= 0,
                "something the character wears is still broken: another for the slot", "nothing the character wears is broken"),
            new ChoresTask(this, Names.TopUpPotions, Do((_, cancellationToken) => roles.Bus.InvokeAsync(new TopUpPotions(), cancellationToken)), _ => roles.BeltStocker.BeltRunsShort() || roles.Restock.TownPortalsShort(),
                // (The tome too: back and forth through a portal at a boss emptied it, eleven in two minutes, and the last
                // way out was on foot through ten levels, Andariel, run3669 22:10:08, 19 December 2026.)
                "the belt or the tome of town portals runs short", "the belt is full enough, and the tome too"),
        ];
        Town = new VisitedTown(this, roles.Ends);
        Routine = new TownRoutine(All, Town, reporter, state);
    }

    /// <summary>The town as a routine sees it, closed through the panels of the visit under way: for a routine of one's own.</summary>
    public IVisitedTown Town { get; }

    /// <summary>Every task, as the profiles name them.</summary>
    public IReadOnlyList<ITownTask> All { get; }

    /// <summary>The visit's pipeline.</summary>
    public TownRoutine Routine { get; }

    /// <summary>The visit under way.</summary>
    /// <exception cref="InvalidOperationException">No visit is under way.</exception>
    public TownVisit Current => _visit ?? throw new InvalidOperationException("A town task run outside a town visit.");

    /// <summary>A visit of <paramref name="profile"/>, clicking through <paramref name="ui"/>.</summary>
    public async Task<TownContext> VisitAsync(TownVisitProfile profile, GameUi ui, CancellationToken cancellationToken = default)
    {
        using (Begin(ui))
            return await Routine.RunAsync(profile, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A visit under way, clicking through <paramref name="ui"/>, until the scope is disposed; the one before it after that.</summary>
    public IDisposable Begin(GameUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var previous = _visit;
        _visit = new TownVisit(ui);
        return new Scope(() => _visit = previous);
    }

    // The town's ends for the routine, closed through the panels of the visit under way.
    private sealed class VisitedTown(TownTasks tasks, TownVisitEnds ends) : IVisitedTown
    {
        public bool InTown => ends.InTown;

        public bool CorpseInTown => ends.CorpseInTown;

        public Task EndVisitAsync(CancellationToken cancellationToken = default) => ends.EndVisitAsync(tasks.Current.Ui, cancellationToken: cancellationToken);
    }

    private sealed class Scope(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}

/// <summary>Runs <see cref="VisitTown"/>.</summary>
public static class VisitTownHandler
{
    /// <summary>
    /// Makes the visit: <paramref name="routine"/> runs the profile's steps, the tasks clicking through a new
    /// <see cref="GameUi"/> (as the bot's selling visit made it: ILegacyInteraction's SellingVisitAsync, stage 69's step 13).
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="tasks">The town's tasks, told of the visit under way.</param>
    /// <param name="routine">The routine that runs the steps: <see cref="TownTasks.Routine"/>, or one of your own registered before <c>AddD2Automation</c>.</param>
    /// <param name="newUi">Makes the panels' clicks of the visit.</param>
    /// <param name="cursor">What puts an item held on the cursor back before the visit begins.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task Handle(VisitTown command, TownTasks tasks, TownRoutine routine, Func<GameUi> newUi, Items.ICursorClearer cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(cursor);
        // (With something held the game takes no belt key and no click on the stash. A charm in hand as the bot was started again: eleven belt keys pressed for nothing, 7 s, and the
        // same with a diamond before; run4410 07:03:22-07:03:33, run4394 00:52:58, 29 December 2026.)
        await cursor.ClearCursorAsync(cancellationToken).ConfigureAwait(false);
        using (tasks.Begin(newUi()))
            await routine.RunAsync(command.Profile, cancellationToken).ConfigureAwait(false);
    }
}
