using D2Dotnet.Automation.Persistence;

namespace D2Dotnet.Automation.Tests;

/// <summary>The tests keep off the live bot's files (<see cref="BotDataFolder"/>).</summary>
public sealed class BotDataFolderTests
{
    [Fact]
    public void The_bot_files_are_the_test_runs_own()
    {
        Assert.Equal(BotDataFolder.Folder, DataFolder.DefaultPath());
        Assert.True(File.Exists(Path.Combine(DataFolder.DefaultPath(), "known-sockets.txt")));
    }
}
