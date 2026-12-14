namespace D2Dotnet.Data;

/// <summary>The game's chance that a blow lands.</summary>
public static class HitChance
{
    /// <summary>
    /// 200% of rating / (rating + defence) times the attacker's level / (both levels), 5 to 95%: Maxroll's "Hit Chance Mechanics"
    /// (https://maxroll.gg/d2/resources/hit-chance-mechanics). Not asked of a spell, which always lands.
    /// </summary>
    /// <param name="rating">The attack rating.</param>
    /// <param name="attackerLevel">The level of who strikes.</param>
    /// <param name="defense">The defence of who is struck.</param>
    /// <param name="targetLevel">The level of who is struck.</param>
    public static double Of(double rating, int attackerLevel, double defense, int targetLevel) =>
        Math.Clamp(2 * rating / Math.Max(1, rating + Math.Max(0, defense)) * attackerLevel / Math.Max(1, attackerLevel + targetLevel), 0.05, 0.95);
}
