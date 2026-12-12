using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Migration;
using Names = D2Dotnet.Automation.Town.TownTaskNames;
using static ChoresTask;

// Stage 37 of docs/architecture.md: the town visit is the library's Activities.TownRoutine, and its tasks are these, each
// wrapping today's TownChores method (or the call TownChores.Run made: the stash's, the cube's, the shop's), with the
// conditions the old Run asked before a call as the task's ShouldRun. TownChores' statics are the tasks' state: when no
// repair is tried again and the gold she had when one last failed (RepairTask), when no hire is tried again
// (HireMercenaryTask), the game the shops were last looked over in (InspectShopsTask) and when the next base hunt may be
// (HuntBasesTask), all as long-lived as the bot (the statics' process); the mercenary's kind and death are the routine's
// TownVisitState. One TownChores is made per visit (its _mercenaryWantsGold is the visit's, as it was), with the GameUi
// the caller gave, as the six callers of new TownChores(...).Run() did; the tasks reach it through Current.
// Stage 38: the tasks of the town's services call them (Bot.Shops, Restock, Stash, Gold, Repairs, Identifier, Cube and
// CubeUpgrades, the library's Town), clicking through the visit's GameUi where the old methods clicked through theirs.
// Stage 39: the runewords are made by the library's RunewordCrafter (Bot.RunewordCrafter); the HireMercenary,
// InspectShops and HuntBases tasks' state is the MercenaryService's and the BaseHunter's (the tasks forward to it).

/// <summary>One visit's TownChores and the panels it clicks through.</summary>
internal sealed record TownVisit(TownChores Chores, GameUi Ui);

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
        await action(v, cancellationToken);
        return TownTaskResult.Done;
    };

    /// <summary>A run that changed something when <paramref name="action"/> says so (bought, worn, made).</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Changes(Func<TownVisit, bool> action) =>
        (v, _) => Task.FromResult(action(v) ? TownTaskResult.Changed : TownTaskResult.Done);

    /// <summary>A run that changed something when <paramref name="action"/> says so, awaited.</summary>
    public static Func<TownVisit, CancellationToken, Task<TownTaskResult>> Changes(Func<TownVisit, CancellationToken, Task<bool>> action) =>
        async (v, cancellationToken) => await action(v, cancellationToken) ? TownTaskResult.Changed : TownTaskResult.Done;
}

/// <summary>Repairs at the town's smith (TownChores.Repair), with what the last failure left.</summary>
// (Stage 38: the state is the library's RepairService's, Bot.Repairs; these stay as forwarders until stage 69.)
internal sealed class RepairTask(TownTasks town) : ChoresTask(town, Names.Repair, Do((v, cancellationToken) => town.Bot.Repairs.RepairAsync(v.Ui, cancellationToken: cancellationToken)))
{
    private readonly Bot _bot = town.Bot;

    /// <summary>No repair tried before this (after the smith asked nothing), unless something worn is broken.</summary>
    public DateTime NoRepairUntil
    {
        get => _bot.Repairs.NoRepairUntil;
        set => _bot.Repairs.NoRepairUntil = value;
    }

    /// <summary>
    /// The gold she had (carried and stashed) when the smith last did not repair (-1 after a repair): a trip to town for
    /// repairs with no more than that fails the same way (run2488: "Repair all equipment: 2030" with 1,809 gold, and a
    /// trip out of the Pit for it twice in three minutes while gold farming).
    /// </summary>
    public int FailedWithGold
    {
        get => _bot.Repairs.FailedWithGold;
        set => _bot.Repairs.FailedWithGold = value;
    }
}

/// <summary>The mercenary hired, or brought back (TownChores.HireMercenary), with when a failed hire is tried again.</summary>
// (Stage 39: the state is the library's MercenaryService's, Bot.Mercenaries; a forwarder until stage 69.)
internal sealed class HireMercenaryTask(TownTasks town) : ChoresTask(town, Names.HireMercenary, Do((v, cancellationToken) => v.Chores.HireMercenaryAsync(cancellationToken: cancellationToken)))
{
    private readonly Bot _bot = town.Bot;

    /// <summary>No hire tried before this (after one failed).</summary>
    public DateTime NoHireUntil
    {
        get => _bot.Mercenaries.NoHireUntil;
        set => _bot.Mercenaries.NoHireUntil = value;
    }
}

/// <summary>The shops looked over for something better to wear (TownChores.InspectShops), once a game.</summary>
// (Stage 39: the state is the library's BaseHunter's, Bot.BaseHunter; a forwarder until stage 69.)
internal sealed class InspectShopsTask(TownTasks town) : ChoresTask(town, Names.InspectShops, Changes((v, cancellationToken) => v.Chores.InspectShopsAsync(cancellationToken: cancellationToken)))
{
    private readonly Bot _bot = town.Bot;

    /// <summary>The seed of the game the shops were last looked over in (their goods are new each game).</summary>
    public uint? LookedOverIn
    {
        get => _bot.BaseHunter.LookedOverIn;
        set => _bot.BaseHunter.LookedOverIn = value;
    }
}

/// <summary>Every reached town's shops looked over for a runeword's base (TownChores.HuntBases), every 30 minutes.</summary>
// (Stage 39: the state is the library's BaseHunter's, Bot.BaseHunter; a forwarder until stage 69.)
internal sealed class HuntBasesTask(TownTasks town) : ChoresTask(town, Names.HuntBases, Changes((v, cancellationToken) => v.Chores.HuntBasesAsync(cancellationToken: cancellationToken)))
{
    private readonly Bot _bot = town.Bot;

    /// <summary>No hunt before this.</summary>
    public DateTime NextHunt
    {
        get => _bot.BaseHunter.NextHunt;
        set => _bot.BaseHunter.NextHunt = value;
    }
}

/// <summary>The bot's town tasks and its <see cref="TownRoutine"/>; a visit is made through <see cref="VisitAsync"/>.</summary>
// (Stage 69, step 13: the town's ITownVisits, the visit the town trips ask, until the library's town visit (step 19); the
// SampleBot registers it.)
internal sealed class TownTasks : ITownVisits
{
    private readonly Bot _bot;
    private TownVisit? _visit;

    public TownTasks(Bot bot)
    {
        _bot = bot;
        Repair = new RepairTask(this);
        HireMercenary = new HireMercenaryTask(this);
        InspectShops = new InspectShopsTask(this);
        HuntBases = new HuntBasesTask(this);
        All =
        [
            new ChoresTask(this, Names.PickUpCorpse, Do((v, cancellationToken) => v.Chores.PickUpCorpseInTownAsync(cancellationToken: cancellationToken)), v => v.Chores.CorpseInTown(),
                "her corpse lies in town", "no corpse of hers in town"),
            new ChoresTask(this, Names.LogCarried, Do(v => v.Chores.LogCarried())),
            new ChoresTask(this, Names.RecoverQuestItems, Do((_, cancellationToken) => bot.RecoverQuestItemsAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.LogMakeableRunewords, Do(_ => bot.Runewords.LogMakeable())),
            new ChoresTask(this, Names.Identify, Do((v, cancellationToken) => bot.Identifier.IdentifyAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.TakeStashedUpgrades, Do((_, cancellationToken) => bot.Stash.TakeUpgradesAsync(cancellationToken: cancellationToken))),
            // (Khalim's Will still in hand once the orb is smashed: her own weapon back; stage 69, step 15: the library's QuestWeapons.)
            new ChoresTask(this, Names.WearOldWeapon, Do((_, cancellationToken) => bot.QuestWeapons.WearOldWeaponAsync(cancellationToken: cancellationToken)), _ => D2Dotnet.Automation.Quests.Act3.KhalimsWillProgress.OrbSmashed(bot.QuestServices),
                "the Compelling Orb is smashed: Khalim's Will is done with", "the Compelling Orb still stands"),
            Repair,
            new ChoresTask(this, Names.WearUpgrades, Do((v, cancellationToken) => v.Chores.WearUpgradesAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.WearSetGroup, Changes((v, cancellationToken) => v.Chores.WearSetGroupAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.GearMercenary, Do((v, cancellationToken) => v.Chores.GearMercenaryAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.CubeUpgrades, Do((_, cancellationToken) => bot.CubeUpgrades.RunAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.StoreTreasures, Do((_, cancellationToken) => bot.Stash.StoreTreasuresAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.FreeBeltForHealing, Do(v => v.Chores.FreeBeltForHealing())),
            HireMercenary,
            new ChoresTask(this, Names.RefillBelt, Do((v, cancellationToken) => bot.BeltRefiller.RefillBeltAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.MergeKeys, Do((v, cancellationToken) => v.Chores.MergeKeysAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.Sell, Do((v, cancellationToken) => v.Chores.SellAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.CloseDialog, Do((_, cancellationToken) => bot.CloseDialogAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.HireWithSaleGold, Do((v, cancellationToken) => v.Chores.HireWithSaleGoldAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.BuyMissingGear, Changes((v, cancellationToken) => v.Chores.BuyMissingGearAsync(cancellationToken: cancellationToken))),
            // (Stage 47: the bow's arrows; the wand for the weapon swap.)
            new ChoresTask(this, Names.Ammunition, Changes((v, cancellationToken) => v.Chores.SeeToAmmunitionAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.WearOnSwap, Changes((v, cancellationToken) => v.Chores.WearOnSwapAsync(cancellationToken: cancellationToken))),
            InspectShops,
            HuntBases,
            // Runewords her runes make in the bases carried (bought, or found), worn when they are upgrades.
            new ChoresTask(this, Names.MakeRunewords, Changes((_, cancellationToken) => bot.RunewordCrafter.MakeAllAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.BuyPotions, Do((v, cancellationToken) => bot.Restock.BuyPotionsAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.BuyKeys, Do((v, cancellationToken) => bot.Restock.BuyKeysAtKeyVendorAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.IdentifyLeftovers, Do((v, cancellationToken) => v.Chores.IdentifyLeftoversAsync(cancellationToken: cancellationToken)), v => v.Chores.HasLeftoversToIdentify(),
                "items still unidentified (the tome was empty until the scrolls just bought)", "nothing left unidentified"),
            new ChoresTask(this, Names.CubeRejuvenations, Do((_, cancellationToken) => bot.Restock.CubeRejuvenationsAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.PackInventory, Do((v, cancellationToken) => v.Chores.PackInventoryAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.KeepReserve, Do((v, cancellationToken) => v.Chores.KeepReserveAsync(cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.RememberGear, Do(_ => bot.Corpses.RememberGear())),
            new ChoresTask(this, Names.StashGold, Do((v, cancellationToken) => bot.Gold.StashGoldAsync(v.Ui, cancellationToken: cancellationToken))),
            new ChoresTask(this, Names.AnnounceQuickVisit, Do(v => v.Chores.AnnounceQuickVisit())),
            new ChoresTask(this, Names.RepairBroken, Do((v, cancellationToken) => bot.Repairs.RepairAsync(v.Ui, cancellationToken: cancellationToken)), v => v.Chores.WearsBroken(),
                "something she wears is broken", "nothing she wears is broken"),
            new ChoresTask(this, Names.ReplaceBroken, Do((v, cancellationToken) => v.Chores.WearUpgradesAsync(cancellationToken: cancellationToken)), v => v.Chores.WearsBroken(),
                "something she wears is still broken: another for the slot", "nothing she wears is broken"),
            new ChoresTask(this, Names.TopUpPotions, Do((v, cancellationToken) => v.Chores.TopUpPotionsAsync(cancellationToken: cancellationToken)), v => v.Chores.BeltRunsShort(),
                "the belt runs short of potions", "the belt is full enough"),
        ];
        Routine = new TownRoutine(All, bot, BotDiagnostics.Reporter);
    }

    /// <summary>Every task, as the profiles name them.</summary>
    public IReadOnlyList<ITownTask> All { get; }

    /// <summary>The visit's pipeline.</summary>
    public TownRoutine Routine { get; }

    /// <summary>The repairs, and what the last failed one left.</summary>
    public RepairTask Repair { get; }

    /// <summary>The mercenary's hire, and when a failed one is tried again.</summary>
    public HireMercenaryTask HireMercenary { get; }

    /// <summary>The look over the shops, once a game.</summary>
    public InspectShopsTask InspectShops { get; }

    /// <summary>The hunt for a runeword's base, every 30 minutes.</summary>
    public HuntBasesTask HuntBases { get; }

    /// <summary>The visit under way.</summary>
    /// <exception cref="InvalidOperationException">No visit is under way.</exception>
    public TownVisit Current => _visit ?? throw new InvalidOperationException("A town task run outside a town visit.");

    /// <summary>The visit under way, or null outside one.</summary>
    public TownVisit? CurrentOrNull => _visit;

    /// <summary>The bot the tasks act for.</summary>
    public Bot Bot => _bot;

    /// <summary>A visit of <paramref name="profile"/>, clicking through <paramref name="ui"/>.</summary>
    public async Task<TownContext> VisitAsync(TownVisitProfile profile, GameUi ui, CancellationToken cancellationToken = default)
    {
        using (Begin(ui))
            return await Routine.RunAsync(profile, cancellationToken: cancellationToken);
    }

    // The visit as the town's roles ask it: through a new GameUi, as the bot's selling visit made it (ILegacyInteraction's
    // SellingVisitAsync: VisitTownAsync(profile, NewUi()), stage 69's step 13).
    async Task ITownVisits.VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken) =>
        await VisitAsync(profile, _bot.NewUi(), cancellationToken: cancellationToken);

    /// <summary>A visit under way (one TownChores for it) until the scope is disposed; the one before it after that.</summary>
    public IDisposable Begin(GameUi ui)
    {
        var previous = _visit;
        _visit = new TownVisit(new TownChores(_bot, ui, _bot.Items), ui);
        return new Scope(() => _visit = previous);
    }

    private sealed class Scope(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
