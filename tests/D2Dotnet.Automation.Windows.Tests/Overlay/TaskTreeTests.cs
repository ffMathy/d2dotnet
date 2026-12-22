using D2Dotnet.Overlay;

namespace D2Dotnet.Automation.Windows.Tests.Overlay;

/// <summary>The panel's tree of tasks: every level while it fits, the outermost and the innermost when deeper.</summary>
public sealed class TaskTreeTests
{
    [Fact]
    public void A_tree_of_up_to_ten_levels_with_the_step_is_shown_whole()
    {
        string[] tasks = ["the quest", "a trip", "a fight"];
        Assert.Equal(tasks, OverlayRenderer.Levels(tasks));
        var nine = Enumerable.Range(1, OverlayRenderer.MostLevels - 1).Select(i => $"task {i}").ToArray();
        Assert.Equal(nine, OverlayRenderer.Levels(nine));
    }

    [Fact]
    public void A_deeper_tree_keeps_the_quest_and_the_innermost_tasks()
    {
        var twelve = Enumerable.Range(1, 12).Select(i => $"task {i}").ToArray();
        var shown = OverlayRenderer.Levels(twelve);
        Assert.Equal(OverlayRenderer.MostLevels - 1, shown.Count);
        Assert.Equal("task 1", shown[0]);
        Assert.Null(shown[1]);
        Assert.Equal(["task 6", "task 7", "task 8", "task 9", "task 10", "task 11", "task 12"], shown.Skip(2));
    }

    [Theory]
    [InlineData("gold to spare: the shops looked over for something better", "gold to spare")]
    [InlineData("Duriel waits: the monsters there would take more than the character has", "Duriel waits")]
    [InlineData("levelling to 87 in StonyTombLevel1", "levelling to 87 in Stony Tomb Level 1")]
    public void A_task_shows_its_headline_the_whole_reason_stays_in_the_log(string reason, string shown)
    {
        // (The user, 17 December 2026: "The tasks themselves should also have shorter text in general.")
        Assert.Equal(shown, D2Dotnet.Overlay.OverlayText.Task(reason));
    }
}
