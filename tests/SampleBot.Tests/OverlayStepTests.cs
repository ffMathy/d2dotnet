namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The panel's line for what she does (<c>OverlayText.Short</c> of D2Dotnet.Overlay, moved from the SampleBot's Overlay at stage 68) speaks to people: no coordinates, no unit ids,
/// names spaced out (CLAUDE.md, "The panel speaks to people").
/// </summary>
public sealed class OverlayStepTests
{
    [Theory]
    // The unit she fights is named without its id, however short the id (an offline game numbers its units from 1).
    [InlineData("fighting DevilkinShaman 284 (closer, out of range)", "Fighting Devilkin Shaman: closer, out of range")]
    [InlineData("fighting Devilkin 288", "Fighting Devilkin")]
    [InlineData("fighting CouncilMember2 12345", "Fighting Council Member")]
    [InlineData("waiting out AmplifyDamage (fighting Fetish 7)", "Waiting out Amplify Damage: fighting Fetish")]
    // A walk's coordinates and steps are left out; a place given only as a position is "a spot".
    [InlineData("walking to Akara (moving to Point { X = 5759, Y = 6028 }, 66 steps left, at Point { X = 5758, Y = 6038 })", "Walking to Akara")]
    [InlineData("opening the chest at Point { X = 7658, Y = 11229 }", "Opening the chest")]
    [InlineData("walking to Point { X = 1, Y = 2 }", "Walking to a spot")]
    // A name's trailing number (the game's "Meshif2") is not the player's.
    [InlineData("opening Meshif2's dialog, attempt 0", "Opening Meshif's dialog, attempt 0")]
    [InlineData("walking to Meshif2", "Walking to Meshif")]
    // An area's number is the floor she is on, and the player's: it stays.
    [InlineData("walking to the way into TowerCellarLevel4", "Walking to the way into Tower Cellar Level 4")]
    [InlineData("walking on through PitLevel1 (teleporting)", "Walking on through Pit Level 1: teleporting")]
    [InlineData("walking to the way into TalRashasTomb3", "Walking to the way into Tal Rashas Tomb 3")]
    public void The_step_is_said_as_a_player_would(string step, string expected) =>
        Assert.Equal(expected, D2Dotnet.Overlay.OverlayText.Short(step));

    [Theory]
    // The last events (bottom left) name the game's things as words too.
    [InlineData("Killed DarkStalker", "Killed Dark Stalker")]
    [InlineData("Killed CouncilMember2", "Killed Council Member")]
    [InlineData("Entered CatacombsLevel2", "Entered Catacombs Level 2")]
    [InlineData("Picked up GreaterHealingPotion", "Picked up Greater Healing Potion")]
    [InlineData("Potion: drinking from belt column 3", "Potion: drinking from belt column 3")]
    [InlineData("Teleported 3 times", "Teleported 3 times")]
    public void The_events_are_said_as_a_player_would(string text, string expected) =>
        Assert.Equal(expected, D2Dotnet.Overlay.OverlayText.Words(text));
}
