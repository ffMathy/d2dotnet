using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// What an item is worth to her, whatever she happens to wear now: which of two the stash keeps when it has room for one. (A
/// good shield is worth what it is worth with a staff in her hands too.)
/// </summary>
/// <remarks>
/// Default <see cref="GearWorth"/>, over the <see cref="IStashPolicy"/>'s scores of single items. Register one of your own
/// before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IItemWorth"/></example>
public interface IItemWorth
{
    /// <summary>What the item is worth to her or to a mercenary; 0: nothing either wears.</summary>
    double WorthOf(Item item, MainPlayer player);
}

/// <summary>The more of what an item is worth to her and to a mercenary.</summary>
public sealed class GearWorth : IItemWorth
{
    private readonly IStashPolicy _items;

    /// <summary>The worth by the scores of <paramref name="items"/>.</summary>
    /// <param name="items">What an item scores for her and for a mercenary.</param>
    public GearWorth(IStashPolicy items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
    }

    /// <inheritdoc/>
    public double WorthOf(Item item, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        // (A broken one as the smith gives it back: broken it scores nothing, and was the one sold whatever it is; but an
        // ethereal one, which no smith repairs.)
        var whole = KeepPolicy.IsBroken(item) && !item.IsEthereal ? GearEvaluator.Repaired(item) : item;
        return Math.Max(_items.Score(whole, player.Class) ?? 0, _items.MercenaryScore(whole) ?? 0);
    }
}
