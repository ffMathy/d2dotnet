using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>A part of Khalim's Will from its chest: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.KhalimsPart"/>.</summary>
// Stage 56 of docs/architecture.md: moved to the library's Quests.Act3.KhalimsPart (FetchKhalimsEye, FetchKhalimsBrain,
// FetchKhalimsHeart), on QuestSteps' Travel and FetchFrom. A forwarder until stage 69 (its place, its id and its title are
// the list's).
internal sealed class KhalimPartQuest(AreaId area, ItemId part) : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);

    // The fetch made anew round the bot asking (it keeps nothing of its own), by the part it fetches.
    private D2Dotnet.Automation.Quests.Act3.KhalimsPart RunOf(Bot bot) => part switch
    {
        ItemId.KhalimsEye => new D2Dotnet.Automation.Quests.Act3.FetchKhalimsEye(bot.QuestServices),
        ItemId.KhalimsBrain => new D2Dotnet.Automation.Quests.Act3.FetchKhalimsBrain(bot.QuestServices),
        ItemId.KhalimsHeart => new D2Dotnet.Automation.Quests.Act3.FetchKhalimsHeart(bot.QuestServices),
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, $"No Khalim's part {part} in {area}."),
    };
}

/// <summary>Khalim's Flail: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.KhalimsFlail"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.KhalimsFlail (Act3.FightCouncil its
// CouncilTactic). A forwarder until stage 69.
internal sealed class KhalimsFlailQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act3.KhalimsFlail RunOf(Bot bot) =>
        new(bot.QuestServices, new D2Dotnet.Automation.Quests.Act3.CouncilTactic(bot.QuestServices, bot));

    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Khalim's Will transmuted: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.TransmuteKhalimsWill"/>.</summary>
// Stage 56 of docs/architecture.md: moved to the library's Quests.Act3.TransmuteKhalimsWill. A forwarder until stage 69.
internal sealed class TransmuteWillQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.TransmuteKhalimsWill(bot.QuestServices).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.TransmuteKhalimsWill(bot.QuestServices).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Compelling Orb: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.CompellingOrb"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.CompellingOrb (Act3.WearWill and
// WearOldWeapon round the orb QuestSteps.Wield and PutBackWeapon). A forwarder until stage 69.
internal sealed class CompellingOrbQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.CompellingOrb(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.CompellingOrb(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Guardian: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.TheGuardian"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.TheGuardian, its moat trick the
// MephistoMoatTactic beside it. A forwarder until stage 69.
internal sealed class MephistoQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act3.TheGuardian RunOf(Bot bot) =>
        new(bot.QuestServices, bot, new D2Dotnet.Automation.Quests.Act3.MephistoMoatTactic(bot.QuestServices, bot, bot.Movement, bot.Mobilities));

    public QuestId Id => QuestId.Act3TheGuardian;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain3];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>To Act 4 through the Hell Gate: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.HellGate"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.HellGate. A forwarder until stage 69
// (LegacyQuestActivity still knows it by its type).
internal sealed class HellGateQuest : IQuest
{
    public string Title => "To Act 4 through the Hell Gate";

    public QuestId Id => QuestId.Act3TheGuardian;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.HellGate(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.HellGate(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Blackened Temple: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.BlackenedTemple"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.BlackenedTemple. A forwarder until stage 69.
internal sealed class BlackenedTempleQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act3.BlackenedTemple RunOf(Bot bot) =>
        new(bot.QuestServices, bot, new D2Dotnet.Automation.Quests.Act3.CouncilTactic(bot.QuestServices, bot));

    public QuestId Id => QuestId.Act3TheBlackenedTemple;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain3];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>Lam Esen's Tome: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.LamEsensTome"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.LamEsensTome. A forwarder until stage 69.
internal sealed class LamEsensTomeQuest : IQuest
{
    public QuestId Id => QuestId.Act3LamEsensTome;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.LamEsensTome(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.Alkor];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.LamEsensTome(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Blade of the Old Religion: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.BladeOfTheOldReligion"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.BladeOfTheOldReligion. A forwarder until
// stage 69.
internal sealed class GidbinnQuest : IQuest
{
    public QuestId Id => QuestId.Act3BladeOfTheOldReligion;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.BladeOfTheOldReligion(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public MonsterId[] RewardGivers => [MonsterId.Ormus];

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.BladeOfTheOldReligion(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Golden Bird: see the library's <see cref="D2Dotnet.Automation.Quests.Act3.GoldenBird"/>.</summary>
// Stage 56 of docs/architecture.md: moved verbatim to the library's Quests.Act3.GoldenBird. A forwarder until stage 69.
internal sealed class GoldenBirdQuest : IQuest
{
    public QuestId Id => QuestId.Act3TheGoldenBird;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act3.GoldenBird(bot.QuestServices, bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act3.GoldenBird(bot.QuestServices, bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>What the Act 3 quests share.</summary>
// Stage 56 of docs/architecture.md: the quests moved to the library's Quests.Act3; FightCouncil went with them (the
// CouncilTactic), FetchFrom too (QuestSteps.FetchFrom), and WearWill (QuestSteps.Wield). What stays is what Act 4 and 5's
// quests, the town's chores and the EquipmentService still call here: GoalMet, WillMade and OrbSmashed (forwarders), and
// the weapon swaps of ILegacyEquipment.
internal static class Act3
{
    /// <summary>True once the quest's goal is met (the reward pending or granted, or the log says completed).</summary>
    // (The rule moved to D2Dotnet.Game.QuestStatusExtensions.IsGoalMet, stage 11.)
    public static bool GoalMet(Bot bot, QuestId id) => bot.Reader.ReadQuests().GetValueOrDefault(id).IsGoalMet();

    /// <summary>True once Khalim's Will is carried or worn, or the orb is smashed with it.</summary>
    // (Stage 56 of docs/architecture.md: moved to the library's Quests.Act3.KhalimsWillProgress; a forwarder until stage 69.)
    public static bool WillMade(Bot bot) => D2Dotnet.Automation.Quests.Act3.KhalimsWillProgress.WillMade(bot);

    /// <summary>
    /// True once the Compelling Orb is smashed: the Khalim's Will quest done (its reward granted, or the goal met in the
    /// game it was done in).
    /// </summary>
    public static bool OrbSmashed(Bot bot) => D2Dotnet.Automation.Quests.Act3.KhalimsWillProgress.OrbSmashed(bot);

    /// <summary>The weapon Khalim's Will replaced, worn again once the orb is smashed.</summary>
    public static UnitId? OldWeapon { get; private set; }

    /// <summary>
    /// The weapon worn before Khalim's Will back in its slot (the will is no use once the orb is smashed: she went to
    /// Mephisto with it in hand); the will into the inventory, or dropped and left when it has no room.
    /// </summary>
    // (Stage 53 of docs/architecture.md: the library's EquipmentService passes the weapon it kept on disk as old; the
    // static is the one remembered otherwise, as before.)
    public static async Task WearOldWeaponAsync(Bot bot, ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default)
    {
        var inventory = bot.Reader.ReadInventory();
        if (!inventory.Items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
            return;
        // (Not remembered after a restart: the best weapon she carries.)
        var player = bot.Player();
        var weapon = inventory.Items.FirstOrDefault(i => i.Id == (old ?? OldWeapon) && i.Location == ItemLocation.Inventory)
            ?? inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !i.IsQuestItem && bot.Items.SlotOf(i) == Slot.Weapon
                                          && bot.Items.CanWear(player, i))
                .MaxBy(i => bot.Items.Score(i, player.Class) ?? 0);
        if (weapon is null)
        {
            Bot.Log($"No weapon of hers to wear again instead of {instead}.");
            return;
        }

        bot.ClosePanels();
        await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(weapon));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken);
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearOldWeapon", cancellationToken);
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } will)
        {
            int width = will.Info?.InventoryWidth ?? 2, height = will.Info?.InventoryHeight ?? 3;
            var carried = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (InventoryPanel.FreePlace(carried, width, height) is { } place)
            {
                bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken);
            }
        }

        bot.ClosePanels();
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor && i.Class == instead) is { } held)
        {
            bot.QuestItems.Remove(instead);
            await bot.ClearCursorAsync(cancellationToken: cancellationToken);
            bot.IgnoreItem(held.Id);
        }

        var worn = bot.Reader.ReadInventory().Items.Any(i => i.Id == weapon.Id && i.Location == ItemLocation.Equipped);
        Bot.Log(worn ? $"Wearing her {weapon.Class} again instead of {instead}." : $"Could not wear her {weapon.Class} again.");
    }

    /// <summary>A quest weapon (Khalim's Will, the Hellforge Hammer) from the inventory into the weapon slot; what was there goes where it was, remembered.</summary>
    // (Stage 53: returns the weapon taken off, null when none was, for the library's EquipmentService.)
    public static async Task<UnitId?> WearInHandAsync(Bot bot, ItemId item, CancellationToken cancellationToken = default)
    {
        var inventory = bot.Reader.ReadInventory();
        if (inventory.Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            return null;
        var will = inventory.Items.FirstOrDefault(i => i.Class == item && i.Location == ItemLocation.Inventory)
            ?? throw new Stuck($"{item} is not in the inventory.");
        bot.ClosePanels();
        await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken);
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await Clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearInHand", cancellationToken);
        // What came off (the old weapon) back where the will was; remembered, to be worn again after the orb.
        UnitId? tookOff = null;
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } old)
        {
            OldWeapon = tookOff = old.Id;
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken);
        }

        bot.ClosePanels();
        await bot.ClearCursorAsync(cancellationToken: cancellationToken);
        if (!bot.Reader.ReadInventory().Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            throw new Stuck($"Could not wear {item}.");
        Bot.Log($"Wearing {item}.");
        return tookOff;
    }
}

/// <summary>
/// The Horadric Cube (horadriccubelayouthd.json, a left panel: the 3 by 4 grid from (431, 534), cells of 98; the
/// Transmute button at (520, 969)): items from the inventory put into it, transmuted, and what comes out taken back
/// into the inventory.
/// </summary>
/// <remarks>
/// Stage 22 of docs/architecture.md: the panel's clicks, grid and button are the library's CubePanel (Bot.CubeUi);
/// what goes in, the room made and the checks stay here until the cube service moves.
/// </remarks>
// Stage 38 of docs/architecture.md: the library's Town.HoradricCube (Bot.Cube); the members below forward to it until
// stage 69.
internal static class HoradricCube
{
    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    public static Task TransmuteAsync(Bot bot, IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true, CancellationToken cancellationToken = default) =>
        bot.Cube.TransmuteAsync(inputs, output, makeRoom, cancellationToken: cancellationToken);

    /// <summary>
    /// Takes everything out of the open cube, one item at a time: picked up from its cell, then into the inventory where
    /// it fits, else dropped at her feet (ClearCursor) and left there. True when something was
    /// taken out (the panels are closed then).
    /// </summary>
    internal static Task<bool> EmptyCubeAsync(Bot bot, CancellationToken cancellationToken = default) => bot.Cube.EmptyCubeAsync(cancellationToken: cancellationToken);
}
