using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The panel's line for what the character does (<c>OverlayText.Short</c> of D2Dotnet.Overlay, moved from the SampleBot's Overlay at stage 68) speaks to people: no coordinates, no unit ids,
/// names spaced out (.claude/rules, "The panel speaks to people").
/// </summary>
public sealed class OverlayStepTests
{
    [Theory]
    // The unit the character fights is named without its id, however short the id (an offline game numbers its units from 1).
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
    // An area's number is the floor the character is on, and the player's: it stays.
    [InlineData("walking to the way into TowerCellarLevel4", "Walking to the way into Tower Cellar Level 4")]
    [InlineData("walking on through PitLevel1 (teleporting)", "Walking on through Pit Level 1: teleporting")]
    [InlineData("walking to the way into TalRashasTomb3", "Walking to the way into Tal Rasha's Tomb 3")]
    [InlineData("walking on through DuranceOfHateLevel2 (teleporting)", "Walking on through Durance of Hate Level 2: teleporting")]
    public void The_step_is_said_as_a_player_would(string step, string expected) =>
        Assert.Equal(expected, D2Dotnet.Overlay.OverlayText.Short(step));

    [Theory]
    // A walk's step stays when the character is there: what the game shows open is what the character does.
    [InlineData("walking to Fara (finding the path)", "NpcShop", "trading with Fara")]
    [InlineData("walking to DeckardCain2 (teleporting)", "NpcInteract", "talking to DeckardCain")]
    [InlineData("opening Fara's dialog, attempt 1", "NpcShop", "trading with Fara")]
    // (The talk's steps, NpcInteractor.OpenDialog: each names the NPC.)
    [InlineData("clicking Fara", "NpcShop", "trading with Fara")]
    [InlineData("going up to Fara", "NpcShop", "trading with Fara")]
    [InlineData("coming at Fara from another side", "NpcShop", "trading with Fara")]
    [InlineData("walking to where DeckardCain2 stands", "NpcInteract", "talking to DeckardCain")]
    [InlineData("walking to the Bank (finding the path)", "Stash", "at the stash")]
    [InlineData("walking to the Act2Waypoint", "Waypoint", "at the waypoint")]
    [InlineData("walking to the Act2Waypoint", "Loading", "waiting for the game to load")]
    [InlineData("fighting SandRaer 154", "Dead", "dead: back to town next")]
    [InlineData("walking to Fara (finding the path)", "", "walking to Fara (finding the path)")]
    [InlineData("away from the portal", "NpcShop", "away from the portal")]
    public void What_the_game_shows_open_is_what_the_character_does(string step, string open, string expected) =>
        Assert.Equal(expected, D2Dotnet.Overlay.OverlayText.Now(step, new OpenMenus
        {
            NpcShop = open == "NpcShop", NpcInteract = open is "NpcInteract" or "NpcShop", Stash = open == "Stash", Waypoint = open == "Waypoint",
        }, loading: open == "Loading", dead: open == "Dead"));

    [Theory]
    // The last events (bottom left) name the game's things as words too.
    [InlineData("Killed DarkStalker", "Killed Dark Stalker")]
    [InlineData("Killed CouncilMember2", "Killed Council Member")]
    [InlineData("Entered CatacombsLevel2", "Entered Catacombs Level 2")]
    [InlineData("Picked up GreaterHealingPotion", "Picked up Greater Healing Potion")]
    [InlineData("Potion: drinking from belt column 3", "Potion: drinking from belt column 3")]
    [InlineData("Teleported 3 times", "Teleported 3 times")]
    // So does the reason given for it (the line under the step).
    [InlineData("skipping the Cadaver, the DarkLord and the others of DuranceOfHateLevel2: too low to give experience", "skipping the Cadaver, the Dark Lord and the others of Durance of Hate Level 2: too low to give experience")]
    [InlineData("Bound TomeOfTownPortal to slot 7", "Bound Tome of Town Portal to slot 7")]
    public void The_events_are_said_as_a_player_would(string text, string expected) =>
        Assert.Equal(expected, D2Dotnet.Overlay.OverlayText.Words(text));
}
