using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The last step before an item is gone: the one place a sale asks, and the one place the held item is dropped. An item on
/// the wish list is refused, whatever chose it, and the log says so. (WantedGuardTests fails on a sale or a drop elsewhere.)
/// </summary>
public sealed partial class WantedGuard
{
    private readonly IWishList _wishes;
    private readonly IScreenAim _aim;
    private readonly IGameInput _input;
    private readonly ILogger _logger;
    private readonly HashSet<UnitId> _putDown = [];

    /// <summary>The guard of what is on <paramref name="wishes"/>.</summary>
    /// <param name="wishes">What the character wants, and why.</param>
    /// <param name="aim">Where the dropped item goes: at their feet.</param>
    /// <param name="input">The click that drops it.</param>
    /// <param name="logger">The log lines.</param>
    public WantedGuard(IWishList wishes, IScreenAim aim, IGameInput input, ILogger<WantedGuard>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(wishes);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(input);
        (_wishes, _aim, _input) = (wishes, aim, input);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the character wants now.</summary>
    public IWishList Wishes => _wishes;

    /// <summary>True when <paramref name="item"/> may be sold; a wanted one is refused, and logged.</summary>
    public bool MaySell(Item item) => May(item, "sold", forQuestItem: false);

    /// <summary>True when <paramref name="item"/> may be dropped; a wanted one is refused, and logged.</summary>
    /// <param name="item">What would be dropped.</param>
    /// <param name="forQuestItem">For a quest item's room: what a shop sells again may go too (see <see cref="GivesWay"/>).</param>
    public bool MayDrop(Item item, bool forQuestItem = false) => May(item, "dropped", forQuestItem);

    /// <summary>
    /// A wanted item that still gives way to a quest item: the shops sell keys, potions and scrolls again, and the two
    /// lowest gems lie about everywhere. (Of these a potion gives way to any wanted item held with no other room.)
    /// </summary>
    public static bool GivesWay(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return !item.IsQuestItem && (item.IsPotion || item.Class is ItemId.Key or ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal || item.IsChippedGem || item.IsStandardGem);
    }

    /// <summary>
    /// A wanted item that gives way to a quest item: what a shop sells again (<see cref="GivesWay"/>), and a unique or set item
    /// (not a runeword), dearly (InventoryKeeper's cost): a quest item comes once, gear the character would wear comes again. (A Set Kite
    /// Shield wished as gear held the Hellforge Hammer's place, run3542 13:18:38, and the kill of Hephasto was lost.)
    /// </summary>
    internal static bool YieldsToQuestItem(Item item) => GivesWay(item) || KeepPolicy.IsTreasure(item) && !item.IsRuneword && !item.IsQuestItem;

    /// <summary>
    /// A healing or mana potion in their bag: dropped for a find's room though it is wanted, by the cube too. (With the cube's
    /// gems in the stash three potions always were, and no find of 2 by 3 had room any more.) A rejuvenation, which no shop
    /// sells, is none.
    /// </summary>
    internal static bool IsSparePotion(Item item) => item.IsHealingPotion || item.IsManaPotion;

    /// <summary>
    /// Drops the item held on the cursor at <paramref name="feet"/>. The choice is made before it is picked up
    /// (<see cref="MayDrop"/>): held, with no room for it anywhere, the next click on the ground would drop it all the same.
    /// </summary>
    public void DropHeld(Item held, Point feet)
    {
        ArgumentNullException.ThrowIfNull(held);
        if (_wishes.For(held) is { } wish && !GivesWay(held))
        {
            Log(_logger, $"The {NameOf(held)} is wanted ({wish.Reason}), but nothing the character carries can make room for it: put down, to be picked up again.");
            _putDown.Add(held.Id);
        }

        _aim.Aim(feet, feet, aimHeight: 0);
        _input.LeftClick();
    }

    /// <summary>
    /// The wanted items put down for want of room since this was last asked: each is told once, so that one that finds no room again is not
    /// fetched and put down without end.
    /// </summary>
    internal IReadOnlySet<UnitId> TakePutDown()
    {
        var down = _putDown.ToHashSet();
        _putDown.Clear();
        return down;
    }

    /// <summary>What was put down is forgotten: a new game has other units.</summary>
    public void ForgetGame() => _putDown.Clear();

    private bool May(Item item, string deed, bool forQuestItem)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_wishes.For(item) is not { } wish || (forQuestItem && YieldsToQuestItem(item)) || (deed == "dropped" && IsSparePotion(item)))
            return true;
        Log(_logger, $"The {NameOf(item)} is not {deed}: wanted, {wish.Reason}.");
        return false;
    }

    /// <summary>An item's name as a player knows it.</summary>
    internal static string NameOf(Item item) => item.Info?.Name is { Length: > 0 } name ? name : item.Class.ToString();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
