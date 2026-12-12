namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The project's first test: the SampleBot's internals are visible here (the test-only grant in SampleBot.csproj), so
/// the golden tests of the next stages can reach <c>Bot</c> and its decisions.
/// </summary>
public sealed class SampleBotVisibleTests
{
    [Fact]
    public void The_bot_is_visible_to_the_tests() =>
        Assert.Equal("SampleBot", typeof(Bot).Assembly.GetName().Name);
}

/// <summary>The tests keep off the live bot's files (<see cref="BotDataFolder"/>).</summary>
public sealed class BotDataFolderTests
{
    [Fact]
    public void The_bot_files_are_the_test_runs_own()
    {
        Assert.Equal(BotDataFolder.Folder, BotFiles.Folder);
        Assert.True(File.Exists(Path.Combine(BotFiles.Folder, "known-sockets.txt")));
    }
}
