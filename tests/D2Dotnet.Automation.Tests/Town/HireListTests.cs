using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Tests.Town;

public class HireListTests
{
    // (Greiz's in Nightmare, run4078 09:21:50, 25 December 2026: Defiance and three with Thorns hired one after another for Might.)
    [Fact]
    public void The_entry_of_the_kind_wanted_is_found_by_the_skill_it_names()
    {
        var entries = HireList.Entries([("/list[0]/row[0]/name[0]", "Hazade"), ("/list[0]/row[0]/skill[1]", "Defiance"), ("/list[0]/row[0]/skill[1]", "Defiance"),
            ("/list[0]/row[1]/skill[1]", "Thorns"), ("/list[0]/row[2]/skill[1]", "Thorns"), ("/list[0]/row[3]/skill[1]", "Might")]);
        Assert.Equal(["Defiance", "Thorns", "Thorns", "Might"], entries);
        Assert.Equal(3, entries.ToList().IndexOf(HireList.SkillOf(MercenaryKind.Act2Offensive, Difficulty.Nightmare)));
        Assert.Empty(HireList.Entries([("/title[0]", "Hire")]));
    }

    [Theory]
    [InlineData(MercenaryKind.Act2Offensive, Difficulty.Hell, "Might")]
    [InlineData(MercenaryKind.Act2Defensive, Difficulty.Hell, "Holy Freeze")]
    [InlineData(MercenaryKind.Act2Offensive, Difficulty.Normal, "Blessed Aim")]
    [InlineData(MercenaryKind.Act2Defensive, Difficulty.Nightmare, "Holy Freeze")]
    [InlineData(MercenaryKind.Act2Defensive, Difficulty.Normal, "Defiance")]
    [InlineData(MercenaryKind.Act1Fire, Difficulty.Normal, "Fire Arrow")]
    public void Each_kind_is_known_by_its_skill(MercenaryKind kind, Difficulty difficulty, string skill) => Assert.Equal(skill, HireList.SkillOf(kind, difficulty));
}
