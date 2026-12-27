namespace D2Dotnet.Automation.World;

/// <summary>The levels a trip to town through a portal undoes the fight of: what was hurt or killed there stands whole again.</summary>
internal static class FightsBegunAnew
{
    /// <summary>True on Arreat Summit: the Ancients turn back to stone, whole, once the character leaves.</summary>
    /// <param name="area">The level.</param>
    public static bool BeginsAnew(this AreaId area) => area == AreaId.ArreatSummit;
}
