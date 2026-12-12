using D2Dotnet.Automation.Migration;

namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of docs/architecture.md: Act 1's quests of the ClearAreaQuest shape, as QuestRunner.Quests listed them
// (Quests.cs), each its own class with the list's arguments.

/// <summary>The Den of Evil: the den cleared from level 3, then Akara.</summary>
public sealed class DenOfEvil(QuestServices services, ILegacyActQuests acts)
    : ClearAreaQuest(services, acts, QuestId.Act1DenOfEvil, AreaId.DenOfEvil, minimumLevel: 3, MonsterId.Akara);

/// <summary>Sisters' Burial Grounds: Blood Raven killed from level 7, then Kashya.</summary>
public sealed class SistersBurialGrounds(QuestServices services, ILegacyActQuests acts)
    : ClearAreaQuest(services, acts, QuestId.Act1SistersBurialGrounds, AreaId.BurialGrounds, minimumLevel: 7, MonsterId.Kashya, MonsterId.BloodRaven);

/// <summary>The Forgotten Tower: the Countess killed in the Tower Cellar's fifth level from level 10, then Akara.</summary>
public sealed class ForgottenTower(QuestServices services, ILegacyActQuests acts)
    : ClearAreaQuest(services, acts, QuestId.Act1TheForgottenTower, AreaId.TowerCellarLevel5, minimumLevel: 10, MonsterId.Akara, superUnique: "TheCountess");

/// <summary>Sisters to the Slaughter: Andariel killed in the Catacombs' fourth level, then Akara.</summary>
public sealed class SistersToTheSlaughter(QuestServices services, ILegacyActQuests acts)
    : ClearAreaQuest(services, acts, QuestId.Act1SistersToTheSlaughter, AreaId.CatacombsLevel4, minimumLevel: 1, MonsterId.Akara, MonsterId.Andariel);
