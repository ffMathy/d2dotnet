using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of docs/architecture.md (section 5.3, "GearStrengthGoal pulls Strength for gear out of ItemRules.IsUpgrade"):
// the SampleBot's ItemRules.StrengthWanted and the check at the top of ItemRules.IsUpgrade that raised it, moved verbatim
// with its comments; GearEvaluator.IsUpgrade asks it first, as the old method did. The build's StrengthFor reads it
// (CharacterBuild.StrengthFor through Bot.Items.StrengthWanted, until the build moves). The log line goes through
// [LoggerMessage] in the same words.

/// <summary>
/// The Strength her gear asks for: what a clear upgrade kept out by Strength alone asked (the most so far, this run).
/// The build raises Strength to it ("enough Strength for the gear").
/// </summary>
public sealed partial class GearStrengthGoal
{
    private readonly ILogger _logger;

    /// <summary>A goal with nothing wanted yet.</summary>
    /// <param name="logger">The "Strength wanted" lines.</param>
    public GearStrengthGoal(ILogger<GearStrengthGoal>? logger = null) => _logger = logger ?? (ILogger)NullLogger.Instance;

    /// <summary>The Strength a clear upgrade kept out by Strength alone asked for (the most so far, this run).</summary>
    public int StrengthWanted { get; private set; }

    /// <summary>
    /// Raises <see cref="StrengthWanted"/> for <paramref name="item"/> when it is kept out by Strength alone, within 40 of
    /// hers and clearly better (8) than what she wears.
    /// </summary>
    public void Consider(GearEvaluator gear, Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        var slot = gear.SlotOf(item);
        // Kept out by Strength alone, within 40 of hers (eight levels' points) and clearly better (8): Strength is raised
        // for it from then on ("enough Strength for the gear").
        if (slot != GearSlot.None && !gear.CanWear(player, item) && item.Info is { } needs && gear.IsForClass(item, player.Class)
            && player.Level >= needs.RequiredLevel && (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) >= needs.RequiredDexterity
            && needs.RequiredStrength > StrengthWanted && needs.RequiredStrength - (player.BaseStats.GetValue(StatId.Strength) ?? 0) <= 40
            && gear.Gain(item, player, equipped) is >= 8)
        {
            StrengthWanted = needs.RequiredStrength;
            Log(_logger, $"Strength wanted: {needs.RequiredStrength} for a {item.Quality} {item.Class} (she has {player.BaseStats.GetValue(StatId.Strength) ?? 0}).");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
