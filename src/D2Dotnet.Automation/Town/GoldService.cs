using D2Dotnet.Automation.Migration;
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
// through the visit's GameUi), still the bot's.

/// <summary>Gold at the stash: what she carries over a float into it, what she lacks taken out, gold for a purchase.</summary>
public sealed partial class GoldService
{
    /// <summary>
    /// Gold kept carried for the town's purchases (potions about 100 each, repairs, the reserve): a visit then needs no
    /// trip to the stash to pay, and a death costs a share of this, not of all of it.
    /// </summary>
    public const int CarryFloat = 12_000;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GoldDialog _gold;
    private readonly LibraryStashPanel _stash;
    private readonly InventoryPanel _inventory;
    private readonly IRestockPlan _plan;
    private readonly ILegacyTownServices _legacy;
    private readonly ILogger _logger;

    /// <summary>The gold moved through <paramref name="gold"/> at the stash.</summary>
    /// <param name="reader">The gold carried and stashed, the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="gold">The gold dialog.</param>
    /// <param name="stash">The stash's panel (its personal tab, where the gold is).</param>
    /// <param name="inventory">The inventory panel (its gold button).</param>
    /// <param name="plan">What the potions want, for the gold taken out for them.</param>
    /// <param name="legacy">What is still the SampleBot's (the object click, the panels' close, the durability).</param>
    /// <param name="logger">The log lines.</param>
    public GoldService(GameReader reader, IGameClock clock, GoldDialog gold, LibraryStashPanel stash, InventoryPanel inventory,
        IRestockPlan plan, ILegacyTownServices legacy, ILogger<GoldService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(legacy);
        (_reader, _clock, _gold, _stash, _inventory, _plan, _legacy) = (reader, clock, gold, stash, inventory, plan, legacy);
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
    /// At the stash (only on a visit that goes there anyway): what she carries over <see cref="CarryFloat"/> into it, or
    /// what she lacks of it taken out.
    /// </summary>
    public void StashGold(GameUi ui)
    {
        var purse = _reader.ReadInventory();
        // (The old two checks, as Movement's numbers: short of the float with gold stashed, what she lacks taken out.)
        var movement = Movement(purse.Gold, purse.StashGold.Sum());
        if (movement < 0)
        {
            WithdrawGold(ui, -movement);
            return;
        }

        if (movement == 0)
            return;
        var deposit = movement;
        if (!_legacy.UseObject(ObjectId.Bank, until: () => _reader.ReadMenus().Stash))
        {
            _legacy.Failure("Could not open the stash.");
            return;
        }

        _clock.Sleep(TimeSpan.FromMilliseconds(400), "TownChores.StashGold");
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        SyncBridge.Run(() => _stash.ShowTabAsync(LibraryStashPanel.PersonalTab));
        SyncBridge.Run(() => _inventory.OpenAsync());
        var gold = _reader.ReadInventory().Gold;
        // (The gold dialog of stage 21: its button, the amount typed over the one it offers, all of it, and Enter.)
        SyncBridge.Run(() => _gold.OpenDepositAsync("TownChores.StashGold"));
        SyncBridge.Run(() => _gold.TypeAmountAsync(deposit, "TownChores.StashGold"));
        _gold.Confirm();
        if (Wait(() => _reader.ReadInventory().Gold < gold, 2))
            Log(_logger, $"Stashed {gold - _reader.ReadInventory().Gold} gold (stash: {_reader.ReadInventory().StashGold.Sum()}).");
        else
            _legacy.Failure("Could not stash the gold.");
        _legacy.StowCursorAndClosePanels(ui);
    }

    /// <summary>
    /// Takes gold out of the stash: all of it, or <paramref name="amount"/> (typed over the dialog's amount, which is all
    /// of it), for a purchase that must not cost more than that.
    /// </summary>
    public void WithdrawGold(GameUi ui, int? amount = null)
    {
        if (_reader.ReadInventory().StashGold.Sum() <= 0 || !_legacy.UseObject(ObjectId.Bank, until: () => _reader.ReadMenus().Stash))
            return;
        _clock.Sleep(TimeSpan.FromMilliseconds(400), "TownChores.WithdrawGold");
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        SyncBridge.Run(() => _stash.ShowTabAsync(LibraryStashPanel.PersonalTab));
        var gold = _reader.ReadInventory().Gold;
        SyncBridge.Run(() => _gold.OpenWithdrawAsync("TownChores.WithdrawGold"));
        if (amount is { } wanted)
            SyncBridge.Run(() => _gold.TypeAmountAsync(wanted, "TownChores.WithdrawGold"));

        _gold.Confirm();
        if (Wait(() => _reader.ReadInventory().Gold > gold, 2))
            Log(_logger, $"Took {_reader.ReadInventory().Gold - gold} gold out of the stash{(amount is { } asked ? $" (asked for {asked})" : "")}.");
        _legacy.StowCursorAndClosePanels(ui);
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
    /// offers all of it (as much as can be carried), confirmed with Enter. The rest goes back with <see cref="StashGold"/>.
    /// </summary>
    public void WithdrawForPotions(GameUi ui)
    {
        if (_legacy.NoPotions)
            return;
        var inventory = _reader.ReadInventory();
        var (room, spare) = _plan.PotionsWanted();
        var tomes = !_legacy.HasItem(ItemId.TomeOfIdentify) || !_legacy.HasItem(ItemId.TomeOfTownPortal);
        var needed = NeededForPurchases(room + spare, _plan.ManaMissing(), tomes, _legacy.LowestDurability(), _plan.SpareMana);
        if (needed <= 0 || inventory.Gold >= needed || inventory.StashGold.Sum() <= 0)
            return;
        if (!_legacy.UseObject(ObjectId.Bank, until: () => _reader.ReadMenus().Stash))
        {
            _legacy.Failure("Could not open the stash to take gold out.");
            return;
        }

        _clock.Sleep(TimeSpan.FromMilliseconds(400), "TownChores.WithdrawForPotions");
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        SyncBridge.Run(() => _stash.ShowTabAsync(LibraryStashPanel.PersonalTab));
        var gold = inventory.Gold;
        SyncBridge.Run(() => _gold.OpenWithdrawAsync("TownChores.WithdrawForPotions"));
        _gold.Confirm();
        if (Wait(() => _reader.ReadInventory().Gold > gold, 2))
            Log(_logger, $"Took {_reader.ReadInventory().Gold - gold} gold out of the stash for potions.");
        else
            _legacy.Failure("Could not take gold out of the stash.");
        _legacy.StowCursorAndClosePanels(ui);
    }

    private bool Wait(Func<bool> condition, double seconds) => TownWaits.Wait(_clock, condition, seconds, "TownChores.Wait");

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
