using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Wolverine;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The belt's last healing or rejuvenation potion drunk in a fight, or for a build that lives on mana the last mana potion, more in the bag: the belt is filled from the bag there and then, with
/// the monsters about, rather than leaving for want of a potion. And before that, in a moment with every monster far off, once a column of healing potions or less is left.
/// </summary>
// (The belt is refilled on the way only with no monster within 12, and a long fight never has such a moment: a Barbarian
// left Tal Rasha's Tombs at 35% with "no healing potion left" and 8 spare healing potions in their bag, run3694 02:14:35,
// 20 December 2026. Mana the same: Osmund, a Necromancer, left the Countess's floor with "no mana potion left" and eight of them in
// the bag, run3901 08:27:50, 23 December 2026. And rejuvenations:
// Aldren, a Paladin, left the palace's cellar at 32% with ten about them, the belt's two drunk and two more in the bag, run3951 21:05:51, 23 December 2026.
// Moving a row from the bag takes some 300 to 650 ms with the inventory open; leaving brings the level back.)
public sealed class BeltRunsDry : IFightTactic
{
    private readonly GameReader _reader;
    private readonly IMessageBus _bus;
    private readonly TimeProvider _time;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    // The most moved at a time: each takes some 150 ms, the character standing still. (All eight that had room, 1.3 s before five
    // Burning Dead Archers: from 84 to 37% life, out of the game; run3949 20:25:30, 23 December 2026. The rest go once it is quiet, or when these are drunk.)
    private const int Most = 3;

    /// <summary>The least time between two refills in fights: a refill that moved nothing is not tried again at once.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(4);

    /// <summary>Fills the belt through <paramref name="bus"/>'s <see cref="RefillBelt"/>.</summary>
    /// <param name="reader">Their belt and bag.</param>
    /// <param name="bus">The commands.</param>
    /// <param name="clock">The time of the last refill.</param>
    public BeltRunsDry(GameReader reader, IMessageBus bus, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _bus, _time) = (reader, bus, clock.Time);
    }

    /// <summary>Whether their build lives on mana, whose last potion counts as the last healing one does (null: healing alone).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <summary>
    /// The monsters about, for a build that fights from afar: no refill while one whose blow the character should not take strikes before it is over; the hop away
    /// comes first (null: not asked).
    /// </summary>
    // (Three potions moved in 0.7 s with the High Council's Geleb Flamefinger beside the character, cursed: 106 % to 61 % of their life, and dead nine seconds later; run4221
    // 05:19:23, 27 December 2026.)
    public MonsterQueries? Monsters { get; init; }

    /// <summary>
    /// Whether the character can hop clear first (null: taken as able to). On foot no better moment comes: the character stands to cast with the same monster as
    /// near, so only one in reach of them now puts the refill off.
    /// </summary>
    // (Osmund out of the game at 44 % with the belt empty of healing and twelve Super Healing Potions in the bag, Korlic dead and Madawc at 19 %: one Ancient 10 steps off for
    // twenty seconds, which comes 11.7 a second, had put off every refill, while the character stood and cast at it; run4610 15:42:04-15:42:58, 1 January 2027.)
    public IMovement? Movement { get; init; }

    // How far every monster still is once a refill is over, for one made before the belt is out of them.
    // (Out of healing potions among the Ancients, the refill refused as Talic was upon them, and the game left with three Super Healing Potions and a full rejuvenation in the
    // bag; the ten seconds before, four hops had each landed 32 to 37 clear of all three; run4272 18:58:46-18:59:00, 27 December 2026.)
    private const int Quiet = 12;

    private bool RunsLow(MainPlayer player, Inventory inventory) => Monsters is { } monsters
        && inventory.Belt.Items.Count(i => i.IsHealingPotion) <= inventory.Belt.Rows && inventory.Belt.Items.Count < inventory.Belt.Rows * 4
        && Bag(inventory).Any(i => i.IsHealingPotion)
        && !monsters.Enemies(player.Position, 45).Any(m => m.Position.DistanceTo(player.Position) - monsters.Comes(m, RefillTakes) <= Quiet);

    // How long a refill takes: the bag opened, three potions moved, the bag shut.
    private const double RefillTakes = 0.7;

    // Whether so many will be upon the character before a refill is over that the character has better things to do than stand with the bag open, unless they need it to live.
    // (Three mana potions moved as some thirty monsters ran up, just after one was drunk: 0.9 s without a step or a cast, 90 % to 36 % of Osmund's life in the next second, and dead;
    // run4569 04:31:35-04:31:39, 31 December 2026.)
    private const int Throng = 4, Upon = 6;

    private bool ThrongComes(MainPlayer player) => Monsters is { } monsters
        && monsters.Enemies(player.Position, 45).Count(m => m.Position.DistanceTo(player.Position) - monsters.Comes(m, RefillTakes) <= Upon) >= Throng;

    /// <inheritdoc/>
    public int Order => 450;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_time.GetUtcNow() - _last < Every)
            return TacticResult.Pass;
        var inventory = _reader.ReadInventory();
        var low = RunsLow(context.Player, inventory);
        if (!low && !NeedsRefill(inventory) && !BeltNeeds.RefillsFrom(inventory.Belt, Bag(inventory), PotionType.Rejuvenation) && !(Profiles?.For(context.Player).UsesMana == true && BeltNeeds.RefillsFrom(inventory.Belt, Bag(inventory), PotionType.Mana)))
            return TacticResult.Pass;
        if (Monsters is { } monsters && Profiles?.For(context.Player).Style.FightsFromAfar == true
            && monsters.HeavyBlowWithin(context.Player, Movement?.Can(MobilityKind.Blink, new MoveContext(context.Player)) == false ? 0 : RefillTakes))
            return TacticResult.Pass;
        if (!NeedsRefill(inventory) && ThrongComes(context.Player))
            return TacticResult.Pass;
        _last = _time.GetUtcNow();
        // (Nothing moved ahead of need, no place for one in the layout's columns: on with the fight.)
        return await _bus.InvokeAsync<int>(new RefillBelt { Most = Most }, cancellationToken).ConfigureAwait(false) == 0 && low ? TacticResult.Pass : TacticResult.Handled;
    }

    private static IEnumerable<Item> Bag(Inventory inventory) => inventory.Items.Where(i => i.Location == ItemLocation.Inventory);

    /// <summary>True when the belt holds no healing potion, has room, and the bag holds one.</summary>
    public static bool NeedsRefill(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return !inventory.Belt.Items.Any(i => i.IsHealingPotion)
            && inventory.Belt.Items.Count < inventory.Belt.Rows * 4
            && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
    }
}
