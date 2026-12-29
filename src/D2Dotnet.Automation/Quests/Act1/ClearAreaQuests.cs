
namespace D2Dotnet.Automation.Quests.Act1;

// Stage 54 of the architecture's migration: Act 1's quests of the ClearAreaQuest shape, as QuestRunner.Quests listed them
// (Quests.cs), each its own class with the list's arguments.

/// <summary>The Den of Evil: the den cleared from level 3, then Akara.</summary>
public sealed class DenOfEvil(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act1DenOfEvil, AreaId.DenOfEvil, MonsterId.Akara)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}

/// <summary>Sisters' Burial Grounds: Blood Raven killed from level 7, then Kashya.</summary>
public sealed class SistersBurialGrounds(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act1SistersBurialGrounds, AreaId.BurialGrounds, MonsterId.Kashya, MonsterId.BloodRaven)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}

/// <summary>The Forgotten Tower: the Countess killed in the Tower Cellar's fifth level from level 10, then Akara.</summary>
public sealed class ForgottenTower(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act1TheForgottenTower, AreaId.TowerCellarLevel5, MonsterId.Akara, superUnique: "TheCountess")
{
    /// <inheritdoc/>
    public override bool NeedsNoOther => true;

    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}

/// <summary>Sisters to the Slaughter: Andariel killed in the Catacombs' fourth level, then Akara.</summary>
public sealed class SistersToTheSlaughter(QuestServices services)
    : ClearAreaQuest(services, QuestId.Act1SistersToTheSlaughter, AreaId.CatacombsLevel4, MonsterId.Akara, MonsterId.Andariel)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}
