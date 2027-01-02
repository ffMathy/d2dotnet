using D2Dotnet.Automation.Survival;
using Xunit;

namespace D2Dotnet.Automation.Tests.Survival;

public class MercenarySaverTests
{
    // (The mercenary dead in the Worldstone Keep from 49 % within four seconds: run4718 21:10:33, 2 January 2027.)
    [Theory]
    [InlineData(35, 3, 5, false, 60, true)]
    [InlineData(49, 3, 5, false, 60, false)] // potions may yet do
    [InlineData(20, 0, 5, false, 60, false)] // nobody about
    [InlineData(20, 3, 0, false, 60, false)] // no portal to go by
    [InlineData(20, 3, 5, true, 3, false)] // home for it last time too, seconds ago
    [InlineData(20, 3, 5, true, 15, true)]
    [InlineData(20, 3, 5, false, 3, true)]
    [InlineData(0, 3, 5, false, 60, false)] // dead
    [InlineData(null, 3, 5, false, 60, false)]
    public void The_character_goes_home_before_the_mercenary_dies(int? life, int about, int portals, bool tookHome, int outFor, bool home) =>
        Assert.Equal(home, MercenarySaver.GoesHome(life, about, portals, tookHome, TimeSpan.FromSeconds(outFor)));
}
