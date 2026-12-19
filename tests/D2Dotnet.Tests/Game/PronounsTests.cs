using D2Dotnet.Game;
using Xunit;

namespace D2Dotnet.Tests.Game;

public sealed class PronounsTests
{
    [Theory]
    [InlineData("What she is after", "What he is after")]
    [InlineData("In her bag (not worn)", "In his bag (not worn)")]
    [InlineData("Worn by her", "Worn by him")]
    [InlineData("her life 84%: drinking", "his life 84%: drinking")]
    [InlineData("The mercenary gave her a potion; she drinks it herself.", "The mercenary gave him a potion; he drinks it himself.")]
    [InlineData("Her second weapons, not in use now", "His second weapons, not in use now")]
    [InlineData("taking her to town", "taking him to town")]
    [InlineData("for her", "for him")]
    [InlineData("the sheet and the herb", "the sheet and the herb")]
    public void A_warlock_s_texts_are_in_a_man_s_words(string woman, string man) =>
        Assert.Equal(man, Pronouns.Say(woman, CharacterClass.Warlock));

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Amazon)]
    [InlineData(CharacterClass.Assassin)]
    public void A_woman_s_texts_stay_as_they_are(CharacterClass @class) =>
        Assert.Equal("What she is after, in her bag", Pronouns.Say("What she is after, in her bag", @class));

    [Fact]
    public void The_classes_that_are_men_are_the_barbarian_the_paladin_the_necromancer_the_druid_and_the_warlock() =>
        Assert.Equal([CharacterClass.Necromancer, CharacterClass.Paladin, CharacterClass.Barbarian, CharacterClass.Druid, CharacterClass.Warlock],
            Enum.GetValues<CharacterClass>().Where(Pronouns.IsMale));
}
