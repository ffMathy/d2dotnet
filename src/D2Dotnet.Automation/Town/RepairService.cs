using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's TownChores.Repair, with its button and the state stage 37 gave the
// Repair task (NoRepairUntil, FailedWithGold: once TownChores' statics), moved verbatim with its comments
// (the task kept views of them until stage 69, step 18). The gate is Wanted, the old first if as a method. The sale of loot to the smith when short of
// gold was the bot's (ILegacyTownServices.SellLootToSmith: the sale, stage 39), the LootSale's since stage 69 (step 14),
// where TownChores' SellLootHere moved. Departure: the times are the clock's
// (the system's in the bot, so the same). Stage 69 (step 5): Bot.RepairsAffordable moved here verbatim, the funds
// requests' farming flag read on the field's mode (FieldMode.Farming, which the FundsRequests set).

/// <summary>Repairs at the town's smith once something worn is below half its durability, or broken.</summary>
public sealed partial class RepairService : IRepairBudget
{
    // The shop's (vendorpanellayouthd, a left panel) repair-all button (button_repair_all; button_repair at x 169 repairs one item at a time).
    private static readonly (int X, int Y) RepairButton = (877 + 40, 1277 + 40);

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ShopService _shops;
    private readonly GoldService _gold;
    private readonly TownServiceRoles _roles;
    private readonly LootSale _sale;
    private readonly FieldMode _fieldMode;
    private readonly GearEvaluator _gear;
    private readonly InventoryPanel _inventory;
    private readonly IGameInput _input;
    private readonly ILogger _logger;

    // The button that repairs one item clicked next, worn or carried (button_repair).
    private static readonly (int X, int Y) RepairOneButton = (169 + 40, 1277 + 40);

    private const int VkUp = 0x26;

    // The carried items the smith did not repair, with the gold the character had: not tried again with no more.
    private readonly Dictionary<string, int> _notRepaired = [];

    /// <summary>The repairs at the smith's shop opened through <paramref name="shops"/>.</summary>
    /// <param name="reader">The worn items and the gold.</param>
    /// <param name="clock">The waits and the time.</param>
    /// <param name="shops">The smith's shop.</param>
    /// <param name="gold">Gold taken out of the stash for the repair.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="sale">The loot sold to the smith when the gold falls short of the repair.</param>
    /// <param name="fieldMode">Whether gold is being farmed (no repairs trip after a failed one until the round ends).</param>
    /// <param name="gear">Which broken items the character carries are worth repairing.</param>
    /// <param name="inventory">Where a carried item is clicked.</param>
    /// <param name="input">The keys that answer the game's question ("Repair ...? Gold: 474").</param>
    /// <param name="logger">The log lines.</param>
    public RepairService(GameReader reader, IGameClock clock, ShopService shops, GoldService gold, TownServiceRoles roles,
        LootSale sale, FieldMode fieldMode, GearEvaluator gear, InventoryPanel inventory, IGameInput input, ILogger<RepairService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(input);
        (_gear, _inventory, _input) = (gear, inventory, input);
        ArgumentNullException.ThrowIfNull(fieldMode);
        _fieldMode = fieldMode;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(gold);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(sale);
        (_reader, _clock, _shops, _gold, _roles, _sale) = (reader, clock, shops, gold, roles, sale);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>No repair tried before this (after the smith asked nothing), unless something worn is broken.</summary>
    public DateTime NoRepairUntil { get; set; } = DateTime.MinValue;

    /// <summary>
    /// The gold the character had (carried and stashed) when the smith last did not repair (-1 after a repair): a trip to town for
    /// repairs with no more than that fails the same way (run2488: "Repair all equipment: 2030" with 1,809 gold, and a
    /// trip out of the Pit for it twice in three minutes while gold farming).
    /// </summary>
    public int FailedWithGold { get; set; } = -1;

    /// <summary>
    /// Whether to repair: something worn below half its durability, gold for it, not within the half hour after the smith
    /// asked nothing (unless something is broken: <paramref name="noRepairUntil"/>), and more gold than when the smith
    /// last did not repair (<paramref name="failedWithGold"/>).
    /// </summary>
    public static bool Wanted(double lowest, bool broken, int gold, DateTime now, DateTime noRepairUntil, int failedWithGold) =>
        // (Not again with no more gold than when the smith last did not: the second try of a visit failed the same way.)
        !(lowest >= 0.5 || gold < 100 || (now < noRepairUntil && !broken) || gold <= failedWithGold);

    // No more gold than when the smith last did not repair: a trip for repairs would fail the same way. Nor while gold
    // farming once they have not: the round ends in town, where repairs are tried with what it brought in (run2524: 5 gold
    // more, 1,814 against 2,030, and out of the Pit for it at once).
    /// <summary>
    /// Whether a trip to town for repairs can pay: more gold (carried and stashed) than when the smith last did not
    /// repair, and not while gold farming once they have not.
    /// </summary>
    public bool RepairsAffordable() =>
        _reader.ReadInventory() is var purse && Affordable(purse.Gold + purse.StashGold.Sum(), FailedWithGold, _fieldMode.Farming);

    /// <summary>
    /// The rule of <see cref="RepairsAffordable"/>: more <paramref name="gold"/> than when the smith last did not repair
    /// (<paramref name="failedWithGold"/>, -1 after a repair), and not while <paramref name="farming"/> once they have not.
    /// </summary>
    public static bool Affordable(int gold, int failedWithGold, bool farming) =>
        gold > failedWithGold && !(farming && failedWithGold >= 0);

    /// <summary>Repairs everything at the town's smith (Charsi, Fara, Hratli, Halbu, Larzuk) once something worn is below half its durability.</summary>
    internal async Task RepairAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var lowest = _roles.Carried.LowestDurability();
        var broken = _reader.ReadInventory().LowestDurability() <= 0;
        var gold = _reader.ReadInventory().Gold + _reader.ReadInventory().StashGold.Sum();
        // (Throws are filled again at any visit, not only below half: thrown to the last one in the field, the character has no attack.)
        var spent = _gear.ThrowsLeft(Equipped()) < WeaponSkills.RefillThrowsBelow;
        var worn = Wanted(spent ? 0 : lowest, broken, gold, Now(), NoRepairUntil, FailedWithGold);
        var spentStaff = StaffToFill(gold);
        if (!worn && spentStaff is null && CarriedToRepair(gold).Count == 0)
            return;
        // The gold for it (a broken shield went unrepaired for want of it: "You do not have enough gold for that").
        // (What their repairs have cost; before the first is seen, what the character carries anyway.)
        await _roles.Bus.InvokeAsync(new BringGoldWithinReach(Math.Max(spentStaff is null ? 0 : FillingCosts, _shops.RepairReserve is > 0 and var known ? known : GoldService.CarryFloat)), cancellationToken).ConfigureAwait(false);
        var smith = ShopService.SmithIn(_roles.Town);
        if (!await _shops.OpenTradeAsync(smith, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {smith}'s shop to repair.");
            return;
        }

        await _shops.On(ui).ShownAsync("TownChores.Repair", cancellationToken).ConfigureAwait(false);
        Log(_logger, "Durability: " + string.Join(", ", Equipped().Select(i => $"{i.Class} {i.GetStat(StatId.Durability)}/{i.GetStat(StatId.MaxDurability)}"
            + (i.IsBroken ? " broken" : "") + (i.IsEthereal ? " ethereal" : ""))));
        if (worn)
            await RepairWornAsync(ui, smith, lowest, cancellationToken).ConfigureAwait(false);
        await RepairCarriedAsync(ui, smith, cancellationToken).ConfigureAwait(false);
        if (spentStaff is not null)
            await FillStaffAsync(ui, smith, spentStaff, cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // What filling a staff's charges is taken to cost at most: with a wand of Lower Resist on the swap the smith took 102,597 gold for it and a pair of gloves (run4551 22:54:26, 30 December
    // 2026), and skills.txt's "cost add" weighs Lower Resist 64,000, Teleport 16,000.
    private const int FillingCosts = BaseHunter.TeleportStaffCosts;

    private DateTime _noFillingUntil = DateTime.MinValue;

    // (One staff in some 270 has Teleport: another takes hours of new games to find, where a wand of Lower Resist is soon bought for less than filling it.)
    private Item? StaffToFill(int gold) => Now() < _noFillingUntil ? null : StaffToFill(Equipped(), gold);

    /// <summary>
    /// The staff of Teleport on the weapon swap that a smith should fill: a quarter of its charges or fewer left, with three times the <paramref name="gold"/> it can cost; null for none.
    /// </summary>
    internal static Item? StaffToFill(IEnumerable<Item> worn, int gold) =>
        gold < 3 * FillingCosts ? null
            : worn.FirstOrDefault(i => WeaponSkills.IsOnSwap(i) && !i.IsEthereal && Teleports(i) is { Most: > 0 } charges && charges.Left * 4 <= charges.Most);

    private static (int Left, int Most)? Teleports(Item item) =>
        item.Stats.Concat(item.BaseStats).Where(s => s.Id == StatId.ItemChargedSkill && s.Layer >> 6 == (int)SkillId.Teleport)
            .Select(s => ((int, int)?)(s.Value & 0xFF, s.Value >> 8)).FirstOrDefault();

    // The smith's shop open: the staff taken in hand, where it can be clicked, filled by the button for one item, and the character's own weapons taken in hand again.
    private async Task FillStaffAsync(GameUi ui, MonsterId smith, Item staff, CancellationToken cancellationToken)
    {
        int Purse() => _reader.ReadInventory() is var purse ? purse.Gold + purse.StashGold.Sum() : 0;
        Item? Held() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == staff.Id);
        var (before, left) = (Purse(), Teleports(staff)?.Left ?? 0);
        var filled = false;
        if (await _roles.Bus.InvokeAsync<bool>(new SwapHands(), cancellationToken).ConfigureAwait(false))
        {
            try
            {
                var hand = QuestWeapons.SlotRects[GearSlot.Weapon];
                filled = await RepairPieceAsync(ui, (hand.X + hand.Width / 2, hand.Y + hand.Height / 2),
                    () => Held() is { } now && Teleports(now)?.Left > left, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // (Never into a fight with the staff in hand: pressed again when the first press was lost.)
                for (var n = 0; n < 2 && Held() is { } held && !WeaponSkills.IsOnSwap(held); n++)
                    await _roles.Bus.InvokeAsync<bool>(new SwapHands(), cancellationToken).ConfigureAwait(false);
            }
        }

        if (filled)
        {
            await WaitAsync(() => Purse() < before, 1.5, cancellationToken).ConfigureAwait(false);
            Log(_logger, $"The {staff.Class} on the weapon swap filled at {smith}: {left} -> {(Held() is { } now ? Teleports(now)?.Left : null)} charges of Teleport, for {before - Purse():N0} gold.");
            _roles.Proof.Proof("the staff of Teleport filled");
            return;
        }

        _noFillingUntil = Now().AddMinutes(30);
        _roles.Proof.Failure($"Could not fill the {staff.Class}'s charges of Teleport at {smith} (gold {before:N0}).");
    }

    // The broken items the character carries that would be worn once repaired, the best first (one for each slot), but those the smith
    // did not repair with as much gold.
    private List<Item> CarriedToRepair(int gold)
    {
        var (player, equipped) = (_roles.Player.Player(), Equipped());
        return _reader.ReadInventory().Items
            .Where(i => i.Location == ItemLocation.Inventory && _gear.IsWorthRepairing(i, player, equipped)
                && gold > _notRepaired.GetValueOrDefault(RunewordPlanner.Fingerprint(i), 0))
            .GroupBy(_gear.SlotOf)
            .Select(s => s.MaxBy(i => _gear.Gain(GearEvaluator.Repaired(i), player, equipped) ?? 0)!)
            .ToList();
    }

    // The smith's shop open: each of them repaired by the button for one item and a click on it; worn by the visit's next step.
    private async Task RepairCarriedAsync(GameUi ui, MonsterId smith, CancellationToken cancellationToken)
    {
        int Purse() => _reader.ReadInventory() is var purse ? purse.Gold + purse.StashGold.Sum() : 0;
        foreach (var item in CarriedToRepair(Purse()))
        {
            var gold = Purse();
            bool Whole() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) is { } now && !KeepPolicy.IsBroken(now);
            if (await RepairPieceAsync(ui, _inventory.CentreOf(item), Whole, cancellationToken).ConfigureAwait(false))
            {
                // (The item reads whole a moment before the gold is taken.)
                await WaitAsync(() => Purse() != gold, 1, cancellationToken).ConfigureAwait(false);
                Log(_logger, $"Repaired the broken {item.Info?.Name ?? item.Class.ToString()} the character carried at {smith}, for {gold - Purse()} gold.");
                _roles.Proof.Proof("a carried item repaired");
            }
            else
            {
                _notRepaired[RunewordPlanner.Fingerprint(item)] = gold;
                _roles.Proof.Failure($"Could not repair the broken {item.Info?.Name ?? item.Class.ToString()} the character carries at {smith} (gold {gold:N0}).");
            }
        }
    }

    // One item repaired: the button for one, a click on it (at a place on the right panel) and Yes to the game's question.
    private async Task<bool> RepairPieceAsync(GameUi ui, (int X, int Y) place, Func<bool> whole, CancellationToken cancellationToken)
    {
        // The game asks first: "Repair Hard Leather Armor, Gold: 474, Yes, No", Yes the row lit (seen at Halbu's); with
        // No lit instead, as in the hirelings' list, Up and Return.
        for (var up = 0; up < 2; up++)
        {
            // (The repair cursor is in no flag: the frames a click takes. The question is a dialog shown by no menu
            // flag either: until a widget not shown before is, 250 ms capping it, the fixed wait it was.)
            ui.ClickLeftPanel(RepairOneButton);
            await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.Repair", cancellationToken: cancellationToken).ConfigureAwait(false);
            var shown = ui.ShownWidgets();
            ui.ClickRightPanel(place);
            await ui.WidgetShownAsync(shown, TimeSpan.FromMilliseconds(250), "TownChores.Repair", cancellationToken).ConfigureAwait(false);
            if (up > 0)
            {
                _input.PressKey(VkUp);
                await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.Repair", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            _roles.Proof.Proof("the smith's question about one item");
            _input.PressKey(VirtualKeys.Return);
            if (await WaitAsync(whole, 1, cancellationToken).ConfigureAwait(false))
                return true;
        }

        return false;
    }

    // All of it by the one button; piece by piece when that would fill the charges of something not worn down as well.
    private async Task<bool> RepairOnceAsync(GameUi ui, double lowest, CancellationToken cancellationToken)
    {
        bool Risen() => _roles.Carried.LowestDurability() > lowest;
        if (!IsRepairedByThePiece(Equipped(), IsDue))
        {
            ui.ClickLeftPanel(RepairButton);
            return await WaitAsync(Risen, 2, cancellationToken).ConfigureAwait(false);
        }

        foreach (var item in Equipped().Where(IsDue))
        {
            var rect = item.Position.X == WeaponSkills.OtherHand ? QuestWeapons.SlotRects[GearSlot.Shield] : QuestWeapons.WornRect(item, _gear.SlotOf(item));
            var done = await RepairPieceAsync(ui, (rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                () => Equipped().FirstOrDefault(i => i.Id == item.Id) is { } now && !IsDue(now), cancellationToken).ConfigureAwait(false);
            Log(_logger, $"The {item.Class} {(done ? "repaired" : "not repaired")} on its own: repairing everything would fill the charges of what is worn too.");
        }

        return Risen();
    }

    /// <summary>
    /// Whether the worn things are repaired one at a time: "repair all" also fills the charges of an item that is not worn down
    /// (<paramref name="due"/> says which are), at far more than the repair itself. (102,597 gold for a pair of gloves, a wand of
    /// Lower Resist on the weapon swap, where a new one costs 72,000; run4551 22:54:26, 30 December 2026.)
    /// </summary>
    internal static bool IsRepairedByThePiece(IEnumerable<Item> worn, Func<Item, bool> due) =>
        worn.Any(i => WeaponSkills.HasSpentCharges(i) && !due(i));

    // Worn down by a quarter or more, or its throws spent; not a wand kept on the swap for its charges.
    private bool IsDue(Item item) => IsWornDown(item) || _gear.ThrowsLeft([item]) < WeaponSkills.RefillThrowsBelow;

    /// <summary>Whether a worn item has lost a quarter of its durability or more (never one no smith should see: <see cref="InventoryExtensions.IsRepairable"/>).</summary>
    internal static bool IsWornDown(Item item) =>
        item.IsRepairable() && (item.IsBroken
            || (item.GetStat(StatId.Durability) is { } now && item.GetStat(StatId.MaxDurability) is > 0 and var most && now <= most * 0.75));

    // The smith's shop open: what the character wears repaired.
    private async Task RepairWornAsync(GameUi ui, MonsterId smith, double lowest, CancellationToken cancellationToken)
    {
        // (No fixed wait after the click: the wait is for their gear's durability to go up.)
        int Purse() => _reader.ReadInventory() is var purse ? purse.Gold + purse.StashGold.Sum() : 0;
        var before = Purse();
        var repaired = await RepairOnceAsync(ui, lowest, cancellationToken).ConfigureAwait(false);
        _roles.Proof.Proof("after the repair click");
        // Short of gold with the smith's shop open: the loot sold to them here (every smith buys) and the repair tried
        // again in the same shop. The repairs come before the visit's sale, which is where their gold comes from (run2611:
        // "Could not repair at Charsi (gold 1,809)", the game's "You do not have enough gold for that", then 15,115 gold
        // from the sale 11 s later and off to the quest with the armour at 39%). Tried once, here: a try after the sale
        // came back at every later visit that sold anything, with a walk to the smith and the half hour's lock cleared
        // (run2612: three failures in five minutes, the third after 88 gold from a key); the cost is not known, so no
        // gold measures a later try.
        if (!repaired && await _roles.Bus.InvokeAsync<int>(new SellLootToSmith(), cancellationToken).ConfigureAwait(false) > 0)
        {
            before = Purse();
            repaired = await RepairOnceAsync(ui, lowest, cancellationToken).ConfigureAwait(false);
        }

        if (repaired)
        {
            // (What it cost, kept as what to keep back for the next: RepairCosts. The gold goes down after the durability
            // goes up, as a purchase's is paid some 700 ms after its click: "for 0 gold" at Charsi, run3655 19:26:13, 19
            // December 2026. 1.5 s caps it, as it does a purchase's payment.)
            await WaitAsync(() => Purse() < before, 1.5, cancellationToken).ConfigureAwait(false);
            var cost = Math.Max(0, before - Purse());
            _shops.Costs?.Paid(cost);
            Log(_logger, $"Repaired at {smith} for {cost:N0} gold (lowest durability was {lowest:P0}); {_shops.RepairReserve:N0} kept back for repairs from now on.");
            FailedWithGold = -1;
        }
        else
        {
            var inventory = _reader.ReadInventory();
            FailedWithGold = inventory.Gold + inventory.StashGold.Sum();
            _roles.Proof.Failure($"Could not repair at {smith} (gold {FailedWithGold:N0}).");
            // (The smith asked nothing: what looks worn is not repairable that way. Not again for a while.)
            NoRepairUntil = Now().AddMinutes(30);
        }
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private List<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
