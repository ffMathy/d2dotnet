using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Wolverine;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The belt's last healing potion drunk in a fight, more in the bag: the belt is filled from the bag there and then, with
/// the monsters about, rather than leaving for want of a potion.
/// </summary>
// (The belt is refilled on the way only with no monster within 12, and a long fight never has such a moment: a Barbarian
// left Tal Rasha's Tombs at 35% with "no healing potion left" and 8 spare healing potions in their bag, run3694 02:14:35,
// 20 December 2026. Moving a row from the bag takes some 300 to 650 ms with the inventory open; leaving brings the level back.)
public sealed class BeltRunsDry : IFightTactic
{
    private readonly GameReader _reader;
    private readonly IMessageBus _bus;
    private readonly TimeProvider _time;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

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

    /// <inheritdoc/>
    public int Order => 450;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_time.GetUtcNow() - _last < Every)
            return TacticResult.Pass;
        var inventory = _reader.ReadInventory();
        if (!NeedsRefill(inventory))
            return TacticResult.Pass;
        _last = _time.GetUtcNow();
        await _bus.InvokeAsync<int>(new RefillBelt(), cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }

    /// <summary>True when the belt holds no healing potion, has room, and the bag holds one.</summary>
    public static bool NeedsRefill(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return !inventory.Belt.Items.Any(i => i.IsHealingPotion)
            && inventory.Belt.Items.Count < inventory.Belt.Rows * 4
            && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
    }
}
