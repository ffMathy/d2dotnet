using D2Dotnet.Automation.Steps.Commands;
using System.Runtime.CompilerServices;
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
// repair is tried again and the gold she had when one last failed (RepairTask), when no hire is tried again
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

    // This visit's HireMercenary left her without a mercenary for want of gold (too little for any, or the resurrection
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

/// <summary>A town task whose run is a routine of the visit under way (one that travels: its journeys nested).</summary>
internal class ChoresRoutineTask : ChoresTask, ITownTaskSteps
{
    private readonly TownTasks _town;
    private readonly Func<TownVisit, StrongBox<TownTaskResult>, Routine> _run;

    public ChoresRoutineTask(TownTasks town, string name, Func<TownVisit, StrongBox<TownTaskResult>, Routine> run)
        : base(town, name, (_, cancellationToken) => Run(town, run, cancellationToken)) => (_town, _run) = (town, run);

    public Routine Run(TownContext context, StrongBox<TownTaskResult> result) => _run(_town.Current, result);

    private static async Task<TownTaskResult> Run(TownTasks town, Func<TownVisit, StrongBox<TownTaskResult>, Routine> run, CancellationToken cancellationToken)
    {
        var result = new StrongBox<TownTaskResult>(TownTaskResult.Done);
        await town.Routine.Runner.RunAsync(run(town.Current, result), cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value;
    }
}

/// <summary>Repairs at the town's smith (TownChores.Repair); what the last failure left is the <see cref="RepairService"/>'s.</summary>
internal sealed class RepairTask(TownTasks town, RepairService repairs)
    : ChoresTask(town, Names.Repair, Do((v, cancellationToken) => repairs.RepairAsync(v.Ui, cancellationToken: cancellationToken)));

/// <summary>
/// The mercenary hired, or brought back (TownChores.HireMercenary): one when none follows her, of one kind all game long.
/// When a failed hire is tried again is the <see cref="MercenaryService"/>'s.
/// </summary>
internal sealed class HireMercenaryTask(TownTasks town, MercenaryService mercenaries)
    : ChoresRoutineTask(town, Names.HireMercenary, (v, _) => mercenaries.HireMercenary(v.Ui, wantsGold => v.MercenaryWantsGold = wantsGold));

/// <summary>A mercenary the gold did not reach, seen to again after the sale once she has the most it can cost (TownChores.HireWithSaleGold).</summary>
internal sealed class HireWithSaleGoldTask(TownTasks town, MercenaryService mercenaries)
    : ChoresRoutineTask(town, Names.HireWithSaleGold, (v, _) =>
    {
        if (!v.MercenaryWantsGold)
            return Routines.Do("", _ => Task.CompletedTask);
        v.MercenaryWantsGold = false;
        return mercenaries.HireWithSaleGold(v.Ui, wantsGold => v.MercenaryWantsGold = wantsGold);
    });

/// <summary>
/// The shops looked over for something better to wear (TownChores.InspectShops), once a game (which game is the
/// <see cref="Items.BaseHunter"/>'s).
/// </summary>
internal sealed class InspectShopsTask(TownTasks town, Items.BaseHunter shops)
    : ChoresTask(town, Names.InspectShops, Changes((v, cancellationToken) => shops.InspectShopsAsync(v.Ui, cancellationToken: cancellationToken)));

/// <summary>
/// Every reached town's shops looked over for a runeword's base (TownChores.HuntBases), every 30 minutes (since when is the
/// <see cref="Items.BaseHunter"/>'s).
/// </summary>
internal sealed class HuntBasesTask(TownTasks town, Items.BaseHunter shops)
    : ChoresRoutineTask(town, Names.HuntBases, (v, result) => shops.HuntBases(v.Ui, bought => result.Value = bought ? TownTaskResult.Changed : TownTaskResult.Done));

/// <summary>
/// The tasks of a town visit, in the order the profiles were made for, and the <see cref="TownRoutine"/> that runs them; a
/// visit is made through <see cref="VisitAsync"/>.
/// </summary>
// (Stage 69, step 13: the town's ITownVisits, the visit the town trips ask.)
public sealed class TownTasks : ITownVisits
{

    private readonly Func<GameUi> _newUi;
    private TownVisit? _visit;

    /// <summary>The town visit's tasks over <paramref name="roles"/>.</summary>
    /// <param name="roles">The services the tasks call.</param>
    /// <param name="newUi">Makes the panels' clicks of a visit asked without its own (<see cref="ITownVisits"/>).</param>
    /// <param name="reporter">Shows each step's reason while it runs.</param>
    /// <param name="state">What the visits keep between them (the mercenary's kind, whether he is dead).</param>
    public TownTasks(TownTaskRoles roles, Func<GameUi> newUi, IActivityReporter reporter, TownVisitState state)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(newUi);
        ArgumentNullException.ThrowIfNull(state);
        _newUi = newUi;
        All =
        [
            new ChoresTask(this, Names.PickUpCorpse, Do((_, cancellationToken) => roles.Ends.PickUpCorpseInTownAsync(cancellationToken: cancellationToken)), _ => roles.Ends.CorpseInTown,
                "her corpse lies in town", "no corpse of hers in town"),
            new ChoresTask(this, Names.LogCarried, Do(_ => roles.Packer.LogCarried())),
            new ChoresTask(this, Names.RecoverQuestItems, Do((_, cancellationToken) => roles.Loot.RecoverQuestItemsAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.LogMakeableRunewords, Do(_ =>
            {
                roles.Runewords.LogMakeable();
                roles.Ends.RefreshWishes();
            })),
            new ChoresTask(this, Names.Identify, Do((v, cancellationToken) => roles.Identifier.IdentifyAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.TakeStashedUpgrades, Do((_, cancellationToken) => roles.Stash.TakeUpgradesAsync(cancellationToken: cancellationToken))),
            // (Khalim's Will still in hand once the orb is smashed: her own weapon back, the one remembered, after the forge as
            // after the orb; stage 69, step 15: the library's QuestWeapons.)
            new ChoresTask(this, Names.WearOldWeapon, Do((_, cancellationToken) => roles.Quests.Equipment!.PutBackAsync(cancellationToken: cancellationToken)),
                _ => roles.Quests.Equipment is { } equipment && (equipment.HasOldWeapon || KhalimsWillProgress.OrbSmashed(roles.Quests)),
                "a quest's weapon may still be in her hand: her own again", "no weapon of hers was taken off for a quest"),
            new RepairTask(this, roles.Repairs),
            new ChoresTask(this, Names.WearUpgrades, Do((v, cancellationToken) => roles.Wearer.WearUpgradesAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.WearSetGroup, Changes((v, cancellationToken) => roles.Wearer.WearSetGroupAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.GearMercenary, Do((v, cancellationToken) => roles.Mercenaries.GearMercenaryAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.CubeUpgrades, Do((_, cancellationToken) => roles.CubeUpgrades.RunAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.StoreTreasures, Do((_, cancellationToken) => roles.Stash.StoreTreasuresAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.ClearBag, Changes((_, cancellationToken) => roles.Stash.ClearBagAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.FreeBeltForHealing, Do((_, cancellationToken) => roles.BeltStocker.FreeBeltForHealingAsync(cancellationToken: cancellationToken))),
            new HireMercenaryTask(this, roles.Mercenaries),
            new ChoresTask(this, Names.RefillBelt, Do((v, cancellationToken) => roles.Belt.RefillBeltAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.MergeKeys, Do((v, cancellationToken) => roles.Packer.MergeKeysAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.Sell, Do((v, cancellationToken) => roles.Seller.SellAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.CloseDialog, Do((_, cancellationToken) => roles.Dialogs.CloseDialogAsync(cancellationToken: cancellationToken))),
            new HireWithSaleGoldTask(this, roles.Mercenaries),
            new ChoresTask(this, Names.BuyMissingGear, Changes((v, cancellationToken) => roles.GearShopper.BuyMissingGearAsync(v.Ui, cancellationToken: cancellationToken))),
            // (Stage 47: the bow's arrows; the wand for the weapon swap.)
            new ChoresTask(this, Names.Ammunition, Changes((v, cancellationToken) => roles.GearShopper.SeeToAmmunitionAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.WearOnSwap, Changes((v, cancellationToken) => roles.Wearer.WearOnSwapAsync(v.Ui, cancellationToken: cancellationToken))),
            new InspectShopsTask(this, roles.BaseHunter),
            new HuntBasesTask(this, roles.BaseHunter),
            // Runewords her runes make in the bases carried (bought, or found), worn when they are upgrades.
            new ChoresTask(this, Names.MakeRunewords, Changes(async (_, cancellationToken) =>
            {
                var made = await roles.RunewordCrafter.MakeAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                if (made)
                    roles.Ends.RefreshWishes();
                return made;
            })),
            // Then the crafts of the cube, of what the runewords leave.
            new ChoresTask(this, Names.CraftItems, Changes(async (_, cancellationToken) =>
            {
                var made = roles.Crafter is { } crafter && await crafter.CraftAsync(cancellationToken).ConfigureAwait(false);
                if (made)
                    roles.Ends.RefreshWishes();
                return made;
            })),
            new ChoresTask(this, Names.BuyPotions, Do((v, cancellationToken) => roles.Restock.BuyPotionsAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.BuyKeys, Do((v, cancellationToken) => roles.Restock.BuyKeysAtKeyVendorAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.Gamble, Changes((v, cancellationToken) => roles.Gambler is { } gambler ? gambler.GambleAsync(v.Ui, cancellationToken) : Task.FromResult(false))),
            new ChoresTask(this, Names.IdentifyLeftovers, Do((v, cancellationToken) => roles.Seller.IdentifyLeftoversAsync(v.Ui, cancellationToken: cancellationToken)), _ => roles.Seller.HasLeftoversToIdentify(),
                "items still unidentified (the tome was empty until the scrolls just bought)", "nothing left unidentified"),
            new ChoresTask(this, Names.CubeRejuvenations, Do((_, cancellationToken) => roles.Restock.CubeRejuvenationsAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.PackInventory, Do((v, cancellationToken) => roles.Packer.PackInventoryAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.KeepReserve, Do(async (v, cancellationToken) =>
            {
                await roles.Seller.SellForReserveAsync(v.Ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                await roles.Packer.KeepReserveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            })),
            new ChoresTask(this, Names.RememberGear, Do(_ => roles.Corpses.RememberGear())),
            new ChoresTask(this, Names.StashGold, Do((v, cancellationToken) => roles.Gold.StashGoldAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.AnnounceQuickVisit, Do(_ => roles.Ends.AnnounceQuickVisit())),
            new ChoresTask(this, Names.RepairBroken, Do((v, cancellationToken) => roles.Repairs.RepairAsync(v.Ui, cancellationToken: cancellationToken)), _ => roles.Wearer.WearsBroken(),
                "something she wears is broken", "nothing she wears is broken"),
            new ChoresTask(this, Names.ReplaceBroken, Do((v, cancellationToken) => roles.Wearer.WearUpgradesAsync(v.Ui, cancellationToken: cancellationToken)), _ => roles.Wearer.WearsBroken(),
                "something she wears is still broken: another for the slot", "nothing she wears is broken"),
            new ChoresTask(this, Names.TopUpPotions, Do((v, cancellationToken) => roles.BeltStocker.TopUpPotionsAsync(v.Ui, cancellationToken: cancellationToken)), _ => roles.BeltStocker.BeltRunsShort(),
                "the belt runs short of potions", "the belt is full enough"),
        ];
        Routine = new TownRoutine(All, new VisitedTown(this, roles.Ends), reporter, state);
    }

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

    // The visit as the town's roles ask it: through a new GameUi, as the bot's selling visit made it (ILegacyInteraction's
    // SellingVisitAsync: VisitTownAsync(profile, NewUi()), stage 69's step 13); sent as VisitTown.
    async Task ITownVisits.VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken) =>
        await (Bus is { } bus ? bus.InvokeAsync(new VisitTown(profile), cancellationToken) : VisitWorkAsync(profile, cancellationToken)).ConfigureAwait(false);

    /// <summary>The commands' bus the visit is sent through; none (built by hand), and it runs here.</summary>
    public Wolverine.IMessageBus? Bus { get; init; }

    // The visit itself, which VisitTown's handler runs.
    internal async Task VisitWorkAsync(TownVisitProfile profile, CancellationToken cancellationToken) =>
        await VisitAsync(profile, _newUi(), cancellationToken).ConfigureAwait(false);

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
    /// <summary>Makes the visit by <paramref name="tasks"/>.</summary>
    /// <param name="command">The command.</param>
    /// <param name="tasks">The town's tasks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(VisitTown command, TownTasks tasks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(tasks);
        return tasks.VisitWorkAsync(command.Profile, cancellationToken);
    }
}
