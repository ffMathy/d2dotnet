using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What a piece of gear is weighed against: her, what she wears, the mercenary (null: none) and what he wears.</summary>
/// <param name="Player">Her.</param>
/// <param name="Equipped">What she wears.</param>
/// <param name="Mercenary">The mercenary, or null.</param>
/// <param name="MercenaryWears">What the mercenary wears.</param>
public sealed record WornGear(MainPlayer Player, IReadOnlyList<Item> Equipped, Monster? Mercenary, IReadOnlyList<Item> MercenaryWears);

/// <summary>What a piece adds, and to whom.</summary>
/// <param name="Gain">What it adds (a point is about a point of life).</param>
/// <param name="ForMercenary">True when it adds more to the mercenary than to her.</param>
public readonly record struct PieceGain(double Gain, bool ForMercenary);

/// <summary>What one more piece of gear would add to what is worn: the question the Horadric Cube's crafts are weighed by.</summary>
/// <remarks>
/// Default <see cref="GearPieceWorth"/>, the gear rules' weighing for the class and build played. Register one of your own
/// before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IPieceWorth"/></example>
public interface IPieceWorth
{
    /// <summary>What wearing <paramref name="piece"/> would add to her set or to the mercenary's, the more of the two; nothing (0) when neither can wear it now.</summary>
    /// <param name="piece">The piece, identified.</param>
    /// <param name="requiredLevel">The level it asks for.</param>
    /// <param name="worn">What is worn now.</param>
    PieceGain Of(Item piece, int requiredLevel, WornGear worn);
}

/// <summary>The gear rules' answer: her set with the piece in its slot, or the mercenary's score of it against what he wears there.</summary>
public sealed class GearPieceWorth : IPieceWorth
{
    private readonly GearEvaluator _gear;

    /// <summary>The worth by <paramref name="gear"/>'s rules.</summary>
    public GearPieceWorth(GearEvaluator gear)
    {
        ArgumentNullException.ThrowIfNull(gear);
        _gear = gear;
    }

    /// <inheritdoc/>
    public PieceGain Of(Item piece, int requiredLevel, WornGear worn)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentNullException.ThrowIfNull(worn);
        var hers = worn.Player.Level >= requiredLevel && _gear.SlotOf(piece) != GearSlot.None && _gear.CanWear(worn.Player, piece)
            ? _gear.Gain(piece, worn.Player, worn.Equipped) ?? 0 : 0;
        var his = 0.0;
        if (worn.Mercenary is { } him && _gear.MercenarySlotOf(piece, him.Class) is var slot and not GearSlot.None
            && (him.GetStat(StatId.Level) ?? int.MaxValue) >= requiredLevel && GearEvaluator.MercenaryCanWear(him, piece))
            his = (_gear.MercenaryScore(piece) ?? 0)
                  - worn.MercenaryWears.Where(w => _gear.MercenarySlotOf(w, him.Class) == slot).Select(w => _gear.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Max();
        return his > Math.Max(hers, 0) ? new PieceGain(his, ForMercenary: true) : new PieceGain(Math.Max(hers, 0), ForMercenary: false);
    }
}
