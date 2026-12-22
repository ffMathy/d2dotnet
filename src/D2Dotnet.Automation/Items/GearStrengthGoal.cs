using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md, "GearStrengthGoal pulls Strength for gear out of ItemRules.IsUpgrade"):
// the SampleBot's ItemRules.StrengthWanted and the check at the top of ItemRules.IsUpgrade that raised it, moved verbatim
// with its comments; GearEvaluator.IsUpgrade asks it first, as the old method did. The build's StrengthFor reads it
// (Build.PointSpender.StrengthFor, since stage 69, step 17). The log line goes through
// [LoggerMessage] in the same words.

/// <summary>
/// The Strength their gear asks for: what a clear upgrade kept out by Strength alone asked (the most so far, this run).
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
    /// Raises <see cref="StrengthWanted"/> for <paramref name="item"/> when it is kept out by Strength alone, by no more than the
    /// points of two levels, and is clearly better (8, and more than those points would be worth in Vitality) than what the character wears.
    /// A base only made up to weigh a runeword in is none: points go to what there is.
    /// </summary>
    public void Consider(GearEvaluator gear, Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(player);
        var slot = gear.SlotOf(item);
        // (It was raised for anything within 40 points: eight levels' Vitality, for a base the character did not have.)
        if (slot == GearSlot.None || RunewordPlanner.IsPlanned(item) || gear.ShortOf(player, item, equipped) is not { Strength: > 0, Dexterity: 0 } lacks
            || lacks.Total > GearEvaluator.PointsToCome(player, GearEvaluator.LevelsForABase))
            return;
        // (Their whole Strength, gear counted, as the game checks it: PointSpender holds this against the same.)
        var has = player.GetStat(StatId.Strength) ?? 0;
        if (has + lacks.Strength > StrengthWanted && gear.Gain(item, player, equipped) is { } gain && gain >= Math.Max(8, lacks.Total * gear.PointWorth(player)))
        {
            StrengthWanted = has + lacks.Strength;
            Log(_logger, $"Strength wanted: {StrengthWanted} for a {item.Quality} {item.Class} (the character has {has}).");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
