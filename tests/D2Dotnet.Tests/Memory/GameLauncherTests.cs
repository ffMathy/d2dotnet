using System.Runtime.Versioning;
using D2Dotnet.Memory;

namespace D2Dotnet.Tests.Memory;

[SupportedOSPlatform("windows")]
public sealed class GameLauncherTests
{
    // (A swap that ended the bot with all it had started closed the game too: 14:12:45, 2 January 2027.)
    [Fact]
    public void The_game_is_started_through_a_command_window_that_is_gone_at_once_so_that_it_is_no_child_of_the_bot()
    {
        var start = GameLauncher.OnItsOwn(Path.Combine("folder of it", "Battle.net.exe"), "--exec=\"launch OSI\"");

        Assert.Equal("cmd.exe", Path.GetFileName(start.FileName));
        Assert.Equal($"/c start \"\" /d \"folder of it\" \"{Path.Combine("folder of it", "Battle.net.exe")}\" --exec=\"launch OSI\"", start.Arguments);
        Assert.True(start.CreateNoWindow);
    }
}
