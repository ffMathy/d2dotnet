using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 41 of the architecture's migration: the class checks of combat and movement are the profile's. The Sorceress's values
/// are the old ones, written out here as the code had them.
/// </summary>
public sealed class ClassChecksTests
{
    // HazardService's OwnFire before stage 41 (Bot.OwnFire before stage 34), with `player.Class == Sorceress`.
    private static readonly string[] OldOwnFire = ["firewall", "firewallmaker", "blaze", "meteorfire"];

    [Fact]
    public void Their_own_ground_fire_is_the_old_set_for_every_sorceress_and_none_for_the_others()
    {
        Assert.Equal(OldOwnFire, Profiles.FireSorceress.OwnGroundFire);
        foreach (var characterClass in Enum.GetValues<CharacterClass>())
        {
            var profile = Profiles.Generic(characterClass);
            if (characterClass == CharacterClass.Sorceress)
                Assert.Equal(OldOwnFire, profile.OwnGroundFire);
            else
                Assert.Empty(profile.OwnGroundFire);
        }
    }

    [Fact]
    public void The_mana_a_teleport_keeps_is_fire_ball_and_meteor_as_before()
    {
        // (Bot.CanCast: ManaCostOf(FireBall) + ManaCostOf(Meteor), whatever the class.)
        Assert.Equal(new[] { SkillId.FireBall, SkillId.Meteor }, Profiles.FireSorceress.MobilityManaReserve);
        foreach (var characterClass in Enum.GetValues<CharacterClass>())
            Assert.Equal(new[] { SkillId.FireBall, SkillId.Meteor }, Profiles.Generic(characterClass).MobilityManaReserve);
    }

    [Fact]
    public void The_provider_gives_the_sorceress_their_profile_s_fire_by_their_class()
    {
        var provider = CharacterProfileProvider.Default;
        Assert.Equal(OldOwnFire, provider.For(CharacterClass.Sorceress).OwnGroundFire);
        Assert.Empty(provider.For(CharacterClass.Paladin).OwnGroundFire);
    }
}
