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
