using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

/// <summary>How many of the blows a shield stops.</summary>
internal static class Blocking
{
    /// <summary>The most the game lets anyone block, in percent.</summary>
    public const int Most = 75;

    // (The shield's own chance alone was counted: a Barbarian's 50 is 75 with the class's 25, a Paladin's 33 is 63 with their 30; 2 January 2027.)
    /// <summary>
    /// The chance to block a blow, in percent: what the shield, its magic and Holy Shield give, and the class's own, by their Dexterity over 15
    /// against twice their level. Nothing without a shield.
    /// </summary>
    /// <param name="data">The game's tables.</param>
    /// <param name="character">The character, as the game has them now.</param>
    public static double ChanceOf(GameDatabase data, MainPlayer character) =>
        character.GetStat(StatId.ChanceToBlock) is > 0 and var shield
            ? Math.Clamp((shield + data.BlockFactorOf(character.Class)) * ((character.GetStat(StatId.Dexterity) ?? 0) - 15) / (2.0 * Math.Max(1, character.Level)), 0, Most)
            : 0;
}
