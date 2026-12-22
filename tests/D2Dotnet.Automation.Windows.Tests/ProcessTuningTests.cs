using System.Diagnostics;

namespace D2Dotnet.Automation.Windows.Tests;

/// <summary>What the bot's process asks of Windows while it plays.</summary>
public sealed class ProcessTuningTests
{
    [Fact]
    public void The_bot_comes_before_what_else_runs_while_the_character_plays_and_not_after()
    {
        var before = Priority();
        using (new ProcessTuning())
            Assert.Equal(ProcessPriorityClass.High, Priority());
        Assert.Equal(before, Priority());
    }

    private static ProcessPriorityClass Priority()
    {
        using var own = Process.GetCurrentProcess();
        return own.PriorityClass;
    }
}
