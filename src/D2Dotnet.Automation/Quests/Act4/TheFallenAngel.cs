
namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of the architecture's migration: the SampleBot's ClearAreaQuest entry for Izual (Quests.cs) as the library's
// ClearAreaQuest shape (stage 54) with the list's arguments, as Act 1's and Radament's are.

/// <summary>The Fallen Angel: Izual killed in the Plains of Despair, then Tyrael (two skill points).</summary>
public sealed class TheFallenAngel(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act4TheFallenAngel, AreaId.PlainsOfDespair, MonsterId.Tyrael2, MonsterId.Izual)
{
    /// <inheritdoc/>
    public override bool NeedsNoOther => true;

    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}
