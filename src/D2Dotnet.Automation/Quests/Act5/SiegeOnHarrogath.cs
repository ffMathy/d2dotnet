using D2Dotnet.Automation.Migration;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of docs/architecture.md: the SampleBot's ClearAreaQuest entry for Shenk (Quests.cs) as the library's
// ClearAreaQuest shape (stage 54) with the list's arguments, as Act 1's, Radament's and Izual's are.

/// <summary>Siege on Harrogath: Shenk the Overseer killed in the Bloody Foothills, then Larzuk (a socketing).</summary>
// Shenk the Overseer is "Siege Boss" in superuniques.txt (by "Shenk the Overseer" the name matched none, and Dac Farren,
// the level's other super unique, was taken for him).
public sealed class SiegeOnHarrogath(QuestServices services, ILegacyActQuests acts)
    : ClearAreaQuest(services, acts, QuestId.Act5SiegeOnHarrogath, AreaId.BloodyFoothills, minimumLevel: 1, MonsterId.Larzuk, superUnique: "Siege Boss");
