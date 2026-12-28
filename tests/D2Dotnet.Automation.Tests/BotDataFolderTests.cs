using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.Tests;

/// <summary>The tests keep off the live bot's folder (<see cref="BotDataFolder"/>).</summary>
public sealed class BotDataFolderTests
{
    [Fact]
    public void The_data_folder_is_the_test_runs_own()
    {
        Assert.Equal(BotDataFolder.Folder, DataFolder.DefaultPath());
    }
}
