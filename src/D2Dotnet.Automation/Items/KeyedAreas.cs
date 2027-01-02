namespace D2Dotnet.Automation.Items;

/// <summary>The areas only the three keys of the Pandemonium event open: nobody comes there on the way through an act, so what stands there says nothing of its gear.</summary>
internal static class KeyedAreas
{
    /// <summary>Whether <paramref name="area"/> is one of them.</summary>
    internal static bool Holds(AreaId area) => area is AreaId.MatronsDen or AreaId.ForgottenSands or AreaId.FurnaceOfPain or AreaId.UberTristram;
}
