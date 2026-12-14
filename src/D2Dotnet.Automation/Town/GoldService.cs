using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using LibraryStashPanel = D2Dotnet.Automation.Steps.Panels.StashPanel;

namespace D2Dotnet.Automation.Town;

// Stage 38 of docs/architecture.md: the SampleBot's TownChores gold (StashGold with CarryFloat, WithdrawGold and
// WithdrawForPotions), moved verbatim with their comments. The gold dialog is the library's GoldDialog (stage 21); what
// the potions want is the IRestockPlan's; the close of the panels is the town chores' (the cursor's item stowed first,
// through the visit's GameUi), the bot's until stage 69 (step 14): now the CursorStower's, with the object click, the
// durability and the rest of what the seam ILegacyTownServices lent in the TownServiceRoles.

/// <summary>Gold at the stash: what she carries over a float into it, what she lacks taken out, gold for a purchase.</summary>
public sealed partial class GoldService
{
    /// <summary>
    /// Gold kept carried for the town's purchases (potions about 100 each, repairs, the reserve): a visit then needs no
    /// trip to the stash to pay, and a death costs a share of this, not of all of it.
    /// </summary>
    public const int CarryFloat = 12_000;

    /// <summary>
    /// The least worth a walk to the stash while gold farming, where everything carried goes into it (see
    /// <see cref="Movement(int, int, bool)"/>).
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

    /// <summary>The gold moved through <paramref name="gold"/> at the stash.</summary>
    /// <param name="reader">The gold carried and stashed, the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="gold">The gold dialog.</param>
    /// <param name="stash">The stash's panel (its personal tab, where the gold is).</param>
    /// <param name="inventory">The inventory panel (its gold button).</param>
    /// <param name="plan">What the potions want, for the gold taken out for them.</param>
    /// <param name="roles">The roles that were the SampleBot's (her, the town, what she carries, the cursor, the panels, the clicks, the pictures).</param>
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
    /// The gold to move at the stash: positive to deposit what she carries over <see cref="CarryFloat"/>, negative to take
    /// out what she lacks of it (as much as the stash holds), 0 for nothing (StashGold's two checks, as numbers).
    /// </summary>
    public static int Movement(int carried, int stashed) =>
        carried < CarryFloat && stashed > 0 ? -Math.Min(CarryFloat - carried, stashed)
        : carried <= CarryFloat ? 0
        : carried - CarryFloat;

    /// <summary>
    /// <see cref="Movement(int, int)"/>, and while gold farming (<paramref name="farming"/>) nothing left carried: a death
    /// drops all she carries (and the next game has no pile of it), while the stash's is safe, and the float is under half
    /// the gold she farms for. Run 2626: 8,622 gold carried into Tal Rasha's Tombs, dead 30 s later, 0 left of the 26,230
    /// she was after. The town's purchases draw on the stash by themselves ("resurrected for 0 gold").
    /// </summary>
    public static int Movement(int carried, int stashed, bool farming) =>
        !farming ? Movement(carried, stashed) : carried >= FarmingLeast ? carried : 0;

    /// <summary>
    /// At the stash (only on a visit that goes there anyway): what she carries over <see cref="CarryFloat"/> into it, or
    /// what she lacks of it taken out.
    /// </summary>
    public async Task StashGoldAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        var purse = _reader.ReadInventory();
        // (The old two checks, as Movement's numbers: short of the float with gold stashed, what she lacks taken out.)
        var movement = Movement(purse.Gold, purse.StashGold.Sum(), _roles.Field.Farming);
        if (movement < 0)
        {
            await WithdrawGoldAsync(ui, -movement, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        if (movement == 0)
            return;
        var deposit = movement;
        if (!await _roles.Objects.Value.UseObjectAsync(ObjectId.Bank, until: () => _reader.ReadMenus().Stash, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not open the stash.");
            return;
        }

        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.StashGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        await _stash.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var gold = _reader.ReadInventory().Gold;
        // (The gold dialog of stage 21: its button, the amount typed over the one it offers, all of it, and Enter.)
        await _gold.OpenDepositAsync("TownChores.StashGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _gold.TypeAmountAsync(deposit, "TownChores.StashGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        _gold.Confirm();
        if (await WaitAsync(() => _reader.ReadInventory().Gold < gold, 2, cancellationToken).ConfigureAwait(false))
            Log(_logger, $"Stashed {gold - _reader.ReadInventory().Gold} gold (stash: {_reader.ReadInventory().StashGold.Sum()}).");
        else
            _roles.Proof.Failure("Could not stash the gold.");
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes gold out of the stash: all of it, or <paramref name="amount"/> (typed over the dialog's amount, which is all
    /// of it), for a purchase that must not cost more than that.
    /// </summary>
    public async Task WithdrawGoldAsync(GameUi ui, int? amount = null, CancellationToken cancellationToken = default)
    {
        if (_reader.ReadInventory().StashGold.Sum() <= 0 || !await _roles.Objects.Value.UseObjectAsync(ObjectId.Bank, until: () => _reader.ReadMenus().Stash, cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.WithdrawGold", cancellationToken: cancellationToken).ConfigureAwait(false);
        var taken = await TakeOutAsync(amount, "TownChores.WithdrawGold", cancellationToken).ConfigureAwait(false);
        if (taken > 0)
            Log(_logger, $"Took {taken} gold out of the stash{(amount is { } asked ? $" (asked for {asked})" : "")}.");
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Where the stash's gold is taken from for <paramref name="amount"/> (null for all of it), in order: the tabs of
    /// <paramref name="stashGold"/> (the personal one, then the shared pages) that hold any, and what each gives. All of
    /// it is counted as hers, so all of it must be within her reach: 1,809 gold on a shared page, never taken out, was
    /// counted for four days of games while she had none to pay a scroll with.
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
    private async Task<int> TakeOutAsync(int? amount, string why, CancellationToken cancellationToken)
    {
        var stashed = _reader.ReadInventory().StashGold;
        var taken = 0;
        foreach (var (tab, take) in Sources(stashed, amount))
        {
            // (The game opens the stash on the tab last shown.)
            if (tab == 0)
                await _stash.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
            else
                await _stash.ShowSharedPageAsync(tab - 1, cancellationToken: cancellationToken).ConfigureAwait(false);
            var gold = _reader.ReadInventory().Gold;
            await _gold.OpenWithdrawAsync(why, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (The dialog offers all of the tab's, or as much as she can carry.)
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
    /// What the town's purchases may cost (potions about 100 each, a tome 500, repairs a few thousand, mana potions when
    /// missing), with the repair reserve on top when anything is wanted; 0 when nothing is.
    /// </summary>
    public static int NeededForPurchases(int potions, bool manaMissing, bool tomesMissing, double lowestDurability, int spareMana)
    {
        // What it may cost: potions about 100 each, a tome 500, repairs a few thousand.
        // (Mana potions missing count too, and the shop keeps the repair reserve unspent: with 1,595 carried, none was
        // taken out and none bought, Shop.Buy stopping under the reserve; out of mana again at Baal's waves.)
        var mana = manaMissing ? spareMana * 300 : 0;
        var needed = potions * 100 + mana + (tomesMissing ? 500 : 0) + (lowestDurability < 0.5 ? 3000 : 0);
        if (needed > 0)
            needed += ShopService.RepairReserve;
        return needed;
    }

    /// <summary>
    /// Takes gold out of the stash when potions, tomes or a repair are needed and little is carried: the withdraw button
    /// offers all of it (as much as can be carried), confirmed with Enter. The rest goes back with <see cref="StashGoldAsync"/>.
    /// </summary>
    public async Task WithdrawForPotionsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (_roles.Field.NoPotions)
            return;
        var inventory = _reader.ReadInventory();
        var (room, spare) = _plan.PotionsWanted();
        var tomes = !_roles.Carried.HasItem(ItemId.TomeOfIdentify) || !_roles.Carried.HasItem(ItemId.TomeOfTownPortal);
        var needed = NeededForPurchases(room + spare, _plan.ManaMissing(), tomes, _roles.Carried.LowestDurability(),
            BeltNeeds.Of(inventory.Belt, _plan.BeltLayout()).GetValueOrDefault(PotionType.Mana) + _plan.SpareMana);
        if (needed <= 0 || inventory.Gold >= needed || inventory.StashGold.Sum() <= 0)
            return;
        if (!await _roles.Objects.Value.UseObjectAsync(ObjectId.Bank, until: () => _reader.ReadMenus().Stash, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not open the stash to take gold out.");
            return;
        }

        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.WithdrawForPotions", cancellationToken: cancellationToken).ConfigureAwait(false);
        var taken = await TakeOutAsync(null, "TownChores.WithdrawForPotions", cancellationToken).ConfigureAwait(false);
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
