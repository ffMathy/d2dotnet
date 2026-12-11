using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md: the three fetches of the SampleBot's QuestRunner.Quests for the Horadric Staff and the
// Tainted Sun (FetchQuestItem with the list's arguments, Quests.cs), each its own class on the FetchQuest shape, done as
// the list's lambdas said; and the SampleBot's Act2.HasStaff, StaffPlaced and StaffDone (QuestsAct2.cs) moved verbatim
// into StaffProgress over the ILegacyQuestSteps seam.

/// <summary>Where the Horadric Staff is: made, carried, or in the orifice.</summary>
public static class StaffProgress
{
    /// <summary>True when the Horadric Staff is carried.</summary>
    public static bool HasStaff(ILegacyQuestSteps bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return bot.HasItem(ItemId.HoradricStaff);
    }

    /// <summary>True once the staff is in the orifice (the Horadric Staff quest is done and the staff is gone).</summary>
    public static bool StaffPlaced(ILegacyQuestSteps bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return !bot.HasItem(ItemId.HoradricStaff)
               && (bot.QuestState(QuestId.Act2TheHoradricStaff) is var status)
               // Completed in the log once made; the staff in the orifice shows as the reward granted (RewardGranted,
               // InProgress7, with PrimaryGoalCompleted in that game; RewardGranted and InProgress7 in the next ones).
               && (status.IsCompleted() || (status & (QuestStatus.PrimaryGoalCompleted | QuestStatus.RewardGranted)) != 0);
    }

    /// <summary>The Horadric Staff made or used: its pieces are no longer wanted.</summary>
    public static bool StaffDone(ILegacyQuestSteps bot) => HasStaff(bot) || StaffPlaced(bot);
}

/// <summary>The Horadric Cube from its chest in the Halls of the Dead's third level.</summary>
public sealed class FetchHoradricCube(QuestServices services)
    : FetchQuest(services, QuestId.Act2TheHoradricStaff, AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest, ItemId.HoradricCube)
{
    /// <inheritdoc/>
    public override string Title => "The Horadric Cube";

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Services.Bot.HasItem(ItemId.HoradricCube);
}

/// <summary>The Staff of Kings (the staff's shaft) from its chest in the Maggot Lair's third level.</summary>
public sealed class FetchStaffOfKings(QuestServices services)
    : FetchQuest(services, QuestId.Act2TheHoradricStaff, AreaId.MaggotLairLevel3, ObjectId.StaffOfKingsChest, ItemId.StaffOfKings)
{
    /// <inheritdoc/>
    public override string Title => "The Staff of Kings";

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.Bot.HasItem(ItemId.StaffOfKings) || StaffProgress.StaffDone(Services.Bot);
}

/// <summary>The Tainted Sun: the Amulet of the Viper from the altar in the Claw Viper Temple's second level.</summary>
public sealed class TaintedSun(QuestServices services)
    : FetchQuest(services, QuestId.Act2TaintedSun, AreaId.ClawViperTempleLevel2, ObjectId.TaintedSunAltar, ItemId.AmuletOfTheViper)
{
    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.Bot.HasItem(ItemId.AmuletOfTheViper) || StaffProgress.StaffDone(Services.Bot);
}
