using System.Globalization;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using LibraryStashPanel = D2Dotnet.Automation.Steps.Panels.StashPanel;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's TownChores gold (StashGold with CarryFloat, WithdrawGold and
// WithdrawForPotions), moved verbatim with their comments. The gold dialog is the library's GoldDialog (stage 21); what
// the potions want is the IRestockPlan's; the close of the panels is the town chores' (the cursor's item stowed first,
// through the visit's GameUi), the bot's until stage 69 (step 14): now the CursorStower's, with the object click, the
// durability and the rest of what the seam ILegacyTownServices lent in the TownServiceRoles.

/// <summary>Gold at the stash: what the character carries over a float into it, what the character lacks taken out, gold for a purchase.</summary>
public sealed partial class GoldService
{
    /// <summary>
    /// Gold kept within the shops' reach (carried, or on the stash's personal tab, which the game's shops draw on by
    /// themselves) for the town's purchases (potions about 100 each, repairs, the reserve).
    /// </summary>
    public const int CarryFloat = 12_000;

    /// <summary>
    /// The least the character carries when gold goes into the stash: less is not worth the walk and the dialog (6 to 8 s). Run 2658
    /// to 2665: 850 to 8,000 gold in or out at most visits, for nothing the shops could not pay for already.
    /// </summary>
    public const int DepositOver = 25_000;

    /// <summary>
    /// The most the stash's personal page holds (run2728, 15 December 2026: "2500000 on their own page" when the deposit of 459,495
    /// failed eleven times in an hour, at 3 to 8 s each).
    /// </summary>
    public const int PersonalMost = 2_500_000;

    /// <summary>
    /// The stash page gold goes into: their own while it has room, else the first shared page with room, each holding
    /// <see cref="PersonalMost"/> of its own (Icy Veins' forum, "Tip: how to save your gold when dying in Diablo 2
    /// Resurrected": 2.5 million a shared tab, and safe there from the death's penalty); null when all are full.
    /// </summary>
    /// <param name="stashGold">The gold on each page, their own first.</param>
    public static int? DepositTab(IReadOnlyList<int> stashGold)
    {
        ArgumentNullException.ThrowIfNull(stashGold);
        for (var tab = 0; tab < Math.Max(1, stashGold.Count); tab++)
        {
            if ((tab < stashGold.Count ? stashGold[tab] : 0) + DepositOver <= PersonalMost)
                return tab;
        }

        return null;
    }

    /// <summary>
    /// The least worth a walk to the stash while gold farming, where everything carried goes into it (see
    /// <see cref="Movement(int, int, int, bool)"/>).
    /// </summary>
    public const int FarmingLeast = 1_000;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GoldDialog _gold;
    private readonly LibraryStashPanel _stash;
    private readonly InventoryPanel _inventory;
    private readonly IRestockPlan _plan;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>What their repairs cost, as the smith has charged them (none: nothing is kept back for them).</summary>
    public RepairCosts? Costs { get; init; }

    /// <summary>The gold moved through <paramref name="gold"/> at the stash.</summary>
    /// <param name="reader">The gold carried and stashed, the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="gold">The gold dialog.</param>
    /// <param name="stash">The stash's panel (its personal tab, where the gold is).</param>
    /// <param name="inventory">The inventory panel (its gold button).</param>
    /// <param name="plan">What the potions want, for the gold taken out for them.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public GoldService(GameReader reader, IGameClock clock, GoldDialog gold, LibraryStashPanel stash, InventoryPanel inventory,
        IRestockPlan plan, TownServiceRoles roles, ILogger<GoldService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _gold, _stash, _inventory, _plan, _roles) = (reader, clock, gold, stash, inventory, plan, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// The gold to move at the stash: positive to deposit, all the character carries once it is more than
    /// <see cref="DepositOver"/> (the shops take the personal tab's by themselves, and all of it is what the dialog offers: no
    /// amount to type, a second less); negative to take out of the <paramref name="shared"/> pages, which the game's shops
    /// do not draw on, what the character carries and has on the <paramref name="personal"/> tab lacks of the float; 0 for nothing.
    /// </summary>
    public static int Movement(int carried, int personal, int shared) =>
        carried > DepositOver ? (personal + DepositOver <= PersonalMost ? carried : 0)
        : -Math.Clamp(CarryFloat - carried - personal, 0, Math.Max(shared, 0));

    /// <summary>
    /// <see cref="Movement(int, int, int)"/>, and while gold farming (<paramref name="farming"/>) nothing left carried: a death
    /// drops all the character carries (and the next game has no pile of it), while the stash's is safe, and the float is under half
    /// the gold the character farms for. Run 2626: 8,622 gold carried into Tal Rasha's Tombs, dead 30 s later, 0 left of the 26,230
    /// the character was after. The town's purchases draw on the stash by themselves ("resurrected for 0 gold").
    /// </summary>
    public static int Movement(int carried, int personal, int shared, bool farming) =>
        !farming ? Movement(carried, personal, shared) : carried >= FarmingLeast ? carried : 0;

    /// <summary>
    /// The gold the game's shops take: what the character carries, then the stash's personal tab; not the shared pages'
    /// (https://us.forums.blizzard.com/en/d2r/t/shared-stash-gold/15461).
    /// </summary>
    public static int WithinReach(Inventory inventory) => VendorPanel.Payable(inventory);

    /// <summary>
    /// Makes <paramref name="wanted"/> gold payable in a shop: what <see cref="WithinReach"/> lacks of it taken out of the
    /// stash's shared pages. No walk to the stash when nothing is lacking, or no shared page has any.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="wanted">The gold to be payable.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task BringWithinReachAsync(GameUi ui, int wanted, CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        if (wanted - WithinReach(inventory) is var lacking and > 0 && inventory.StashGold.Skip(1).Any(g => g > 0))
            await WithdrawAsync(ui, lacking, sharedOnly: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// All the character carries into the stash once it is much, or what the character lacks of <see cref="CarryFloat"/> taken out of its shared pages
    /// (see <see cref="Movement(int, int, int)"/>).
    /// </summary>
    internal async Task StashGoldAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        await GatherOnOwnPageAsync(ui, cancellationToken).ConfigureAwait(false);
        var purse = _reader.ReadInventory();
        var into = DepositTab(purse.StashGold);
        var movement = Movement(purse.Gold, into is { } tab ? purse.StashGold[tab] : PersonalMost, purse.StashGold.Skip(1).Sum(), _roles.Field.Farming);
        if (movement < 0)
        {
            await WithdrawAsync(ui, -movement, sharedOnly: true, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (movement == 0)
            return;
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.Bank, () => _reader.ReadMenus().Stash), cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not open the stash.");
            return;
        }

        // (Counted before the game had taken what the mercenary's return cost, there may be none left to stash: 2 s waited for it to go down from 0; run4216
        // 03:58:36, 27 December 2026.)
        if (movement > 0 && _reader.ReadInventory().Gold == 0)
        {
            await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        // (The stash's flag is seen up; its tabs take a click once drawn.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.StashGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        if (into is null or 0)
            await _stash.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
        else
            await _stash.ShowSharedPageAsync(into.Value - 1, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var gold = _reader.ReadInventory().Gold;
        // (The gold dialog of stage 21: its button, and Enter for what it offers, which is all of it.)
        await _gold.OpenDepositAsync("TownChores.StashGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        _gold.Confirm();
        if (await WaitAsync(() => _reader.ReadInventory().Gold < gold, 2, cancellationToken).ConfigureAwait(false))
            Log(_logger, $"Stashed {gold - _reader.ReadInventory().Gold} gold (stash: {_reader.ReadInventory().StashGold.Sum()}).");
        else
            _roles.Proof.Failure(_reader.ReadInventory() is var now
                ? string.Create(CultureInfo.InvariantCulture, $"Could not stash the gold: {now.Gold} carried, {now.StashGold.FirstOrDefault()} on their own page, {now.StashGold.Skip(1).Sum()} on the shared ones; the stash panel {(_reader.ReadMenus().Stash ? "open" : "closed")}.")
                : "Could not stash the gold.");
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// How much of the shared pages' gold goes onto their own page in one trip: what they hold, what their page has room for, and
    /// what the character can carry between the two (ten thousand a level, less what the character carries); 0 when under
    /// <see cref="DepositOver"/> (not worth the stash's dialogs).
    /// </summary>
    /// <param name="carried">Gold carried.</param>
    /// <param name="personal">Gold on their own page.</param>
    /// <param name="shared">Gold on the shared pages.</param>
    /// <param name="level">Their level.</param>
    // (The user, 15 December 2026: the shops, gambling and the mercenaries take only what the character carries and their own page's,
    // so the shared pages' gold belongs on theirs, up to its 2,500,000. The carry limit is the game's: level times 10,000,
    // classic.battle.net's Diablo II basics, "Gold".)
    public static int ToOwnPage(int carried, int personal, int shared, int level)
    {
        var amount = Math.Min(shared, Math.Min(PersonalMost - personal, level * 10_000 - carried));
        return amount >= DepositOver ? amount : 0;
    }

    // The shared pages' gold onto their own page, as much as one trip carries (see ToOwnPage): taken out, then put in.
    private async Task GatherOnOwnPageAsync(GameUi ui, CancellationToken cancellationToken)
    {
        var purse = _reader.ReadInventory();
        var level = _reader.ReadMainPlayer()?.GetStat(StatId.Level) ?? 1;
        var amount = purse.StashGold.Count < 2 ? 0 : ToOwnPage(purse.Gold, purse.StashGold[0], purse.StashGold.Skip(1).Sum(), level);
        if (amount <= 0)
            return;
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.Bank, () => _reader.ReadMenus().Stash), cancellationToken).ConfigureAwait(false))
            return;
        // (The stash's flag is seen up; its tabs take a click once drawn.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.GatherGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        var taken = await TakeOutAsync(amount, sharedOnly: true, "TownChores.GatherGold", cancellationToken).ConfigureAwait(false);
        if (taken > 0)
        {
            await _stash.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var gold = _reader.ReadInventory().Gold;
            await _gold.OpenDepositAsync("TownChores.GatherGold", cancellationToken: cancellationToken).ConfigureAwait(false);
            _gold.Confirm();
            if (await WaitAsync(() => _reader.ReadInventory().Gold < gold, 2, cancellationToken).ConfigureAwait(false))
                Log(_logger, $"Moved {taken:N0} gold from the shared pages to their own (their page: {_reader.ReadInventory().StashGold.FirstOrDefault():N0}).");
            else
                _roles.Proof.Failure($"Took {taken} gold off the shared pages but could not put it on their own.");
        }

        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes gold out of the stash: all of it, or <paramref name="amount"/> (typed over the dialog's amount, which is all
    /// of it), for a purchase that must not cost more than that.
    /// </summary>
    internal Task WithdrawGoldAsync(GameUi ui, int? amount = null, CancellationToken cancellationToken = default) =>
        WithdrawAsync(ui, amount, sharedOnly: false, cancellationToken);

    private async Task WithdrawAsync(GameUi ui, int? amount, bool sharedOnly, CancellationToken cancellationToken)
    {
        if (_reader.ReadInventory().StashGold.Sum() <= 0 || !await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.Bank, () => _reader.ReadMenus().Stash), cancellationToken).ConfigureAwait(false))
            return;
        // (The stash's flag is seen up; its tabs take a click once drawn.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.WithdrawGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        var taken = await TakeOutAsync(amount, sharedOnly, "TownChores.WithdrawGold", cancellationToken).ConfigureAwait(false);
        if (taken > 0)
            Log(_logger, $"Took {taken} gold out of the stash{(amount is { } asked ? $" (asked for {asked})" : "")}.");
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Where the stash's gold is taken from for <paramref name="amount"/> (null for all of it), in order: the tabs of
    /// <paramref name="stashGold"/> (the personal one, then the shared pages) that hold any, and what each gives. All of
    /// it is counted as theirs, so all of it must be within their reach: 1,809 gold on a shared page, never taken out, was
    /// counted for four days of games while the character had none to pay a scroll with.
    /// </summary>
    public static IReadOnlyList<(int Tab, int Amount)> Sources(IReadOnlyList<int> stashGold, int? amount)
    {
        ArgumentNullException.ThrowIfNull(stashGold);
        var sources = new List<(int Tab, int Amount)>();
        var left = amount ?? int.MaxValue;
        for (var tab = 0; tab < stashGold.Count && left > 0; tab++)
        {
            var take = Math.Min(left, stashGold[tab]);
            if (take <= 0)
                continue;
            sources.Add((tab, take));
            left -= take;
        }

        return sources;
    }

    // Takes the amount (null: all of it) out of the open stash, from each tab that holds gold in turn (no withdraw button
    // is pressed on one that holds none: it opens no dialog, and the Enter meant for it opened the chat). Returns what came.
    private async Task<int> TakeOutAsync(int? amount, bool sharedOnly, string why, CancellationToken cancellationToken)
    {
        var stashed = _reader.ReadInventory().StashGold;
        var taken = 0;
        _stash.Opened();
        foreach (var (tab, take) in Sources(sharedOnly ? [0, .. stashed.Skip(1)] : stashed, amount))
        {
            // (The game opens the stash on the tab last shown.)
            if (tab == 0)
                await _stash.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
            else
                await _stash.ShowSharedPageAsync(tab - 1, cancellationToken: cancellationToken).ConfigureAwait(false);
            var gold = _reader.ReadInventory().Gold;
            await _gold.OpenWithdrawAsync(why, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (The dialog offers all of the tab's, or as much as the character can carry.)
            if (take < stashed[tab])
                await _gold.TypeAmountAsync(take, why, cancellationToken: cancellationToken).ConfigureAwait(false);
            _gold.Confirm();
            if (await WaitAsync(() => _reader.ReadInventory().Gold > gold, 2, cancellationToken).ConfigureAwait(false))
                taken += _reader.ReadInventory().Gold - gold;
            else
                _roles.Proof.Failure($"The {take} gold on the stash's {(tab == 0 ? "personal tab" : $"shared page {tab}")} did not come out.");
        }

        return taken;
    }

    /// <summary>
    /// What the town's purchases may cost (potions about 100 each, a tome 500, a repair what their repairs have cost, mana
    /// potions when missing), with the repair reserve on top when anything is wanted; 0 when nothing is.
    /// </summary>
    /// <param name="potions">The potions wanted.</param>
    /// <param name="manaMissing">Whether mana potions are missing.</param>
    /// <param name="tomesMissing">Whether a tome is missing.</param>
    /// <param name="lowestDurability">The lowest durability of what the character wears, 0 to 1.</param>
    /// <param name="spareMana">The mana potions wanted when they are missing.</param>
    /// <param name="repairs">What a repair of theirs costs (<see cref="ShopService.RepairReserve"/>).</param>
    public static int NeededForPurchases(int potions, bool manaMissing, bool tomesMissing, double lowestDurability, int spareMana, int repairs)
    {
        // What it may cost: potions about 100 each, a tome 500, a repair what theirs have cost.
        // (Mana potions missing count too, and the shop keeps the repair reserve unspent: with 1,595 carried, none was
        // taken out and none bought, Shop.Buy stopping under the reserve; out of mana again at Baal's waves.)
        var mana = manaMissing ? spareMana * 300 : 0;
        var needed = potions * 100 + mana + (tomesMissing ? 500 : 0) + (lowestDurability < 0.5 ? repairs : 0);
        if (needed > 0)
            needed += repairs;
        return needed;
    }

    /// <summary>
    /// Takes gold out of the stash when potions, tomes or a repair are needed and little is carried: the withdraw button
    /// offers all of it, confirmed with Enter. Only what the shops do not reach by themselves (see <see cref="WithinReach"/>).
    /// </summary>
    internal async Task WithdrawForPotionsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (_roles.Field.NoPotions)
            return;
        var inventory = _reader.ReadInventory();
        var (room, spare) = _plan.PotionsWanted();
        var tomes = !_roles.Carried.HasItem(ItemId.TomeOfIdentify) || !_roles.Carried.HasItem(ItemId.TomeOfTownPortal);
        var needed = NeededForPurchases(room + spare, _plan.ManaMissing(), tomes, _roles.Carried.LowestDurability(),
            BeltNeeds.Of(inventory.Belt, _plan.BeltLayout()).GetValueOrDefault(PotionType.Mana) + _plan.SpareMana, Costs?.Reserve() ?? 0);
        if (needed <= 0 || WithinReach(inventory) >= needed || inventory.StashGold.Skip(1).Sum() <= 0)
            return;
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.Bank, () => _reader.ReadMenus().Stash), cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not open the stash to take gold out.");
            return;
        }

        // (The stash's flag is seen up; its tabs take a click once drawn.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.WithdrawForPotions", cancellationToken: cancellationToken).ConfigureAwait(false);
        var taken = await TakeOutAsync(needed - WithinReach(inventory), sharedOnly: true, "TownChores.WithdrawForPotions", cancellationToken).ConfigureAwait(false);
        if (taken > 0)
            Log(_logger, $"Took {taken} gold out of the stash for potions.");
        else
            _roles.Proof.Failure("Could not take gold out of the stash.");
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
