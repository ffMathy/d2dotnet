using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Survival;

namespace D2Dotnet.Automation.Farming;

// Stage 69 (step 17) of the architecture's migration: the SampleBot's Bot.Farming.cs's FarmingMode, which the gold farm run set
// through the ILegacyFarming seam, moved verbatim over the roles that hold the settings.

/// <summary>
/// The field's settings while gold is farmed: no potion bought or drunk, chests and drops gone for from farther off.
/// </summary>
public sealed class FarmingMode
{
    private readonly FieldMode _field;
    private readonly IObjectReach _objects;
    private readonly IPickupReach _loot;

    /// <summary>The settings of <paramref name="field"/>, <paramref name="objects"/> and <paramref name="loot"/>.</summary>
    /// <param name="field">Whether potions are bought and drunk.</param>
    /// <param name="objects">How far off chests are gone to (the ShrineUser's).</param>
    /// <param name="loot">How far off drops are gone for (the LootCollector's).</param>
    public FarmingMode(FieldMode field, IObjectReach objects, IPickupReach loot)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(loot);
        (_field, _objects, _loot) = (field, objects, loot);
    }

    /// <summary>
    /// Gold farming's way on (<paramref name="on"/>) or back to the usual one: no potions bought or drunk, chests within
    /// 30 and pick-ups within 25 (12 and 15 otherwise), and only champions, uniques and chests stopped for.
    /// </summary>
    public void Set(bool on)
    {
        _field.NoPotions = on;
        _field.OnlyWorth = on ? Engagement.IsPrize : null;
        _objects.ObjectReach = on ? 30 : 12;
        _loot.PickupReach = on ? 25 : 15;
    }
}
