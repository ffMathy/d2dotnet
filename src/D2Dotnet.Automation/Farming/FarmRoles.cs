using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Farming;

// Stage 69 (step 17) of the architecture's migration: what both farm runs borrowed from the SampleBot's bot through the
// ILegacyFarming seam, now the roles that do it, handed to each run together (as the ActQuestRoles are to the quests'
// services). What only one run asks is in its constructor.

/// <summary>
/// The roles every farm run takes its steps with: the game's reads, the act's map (the difficulty), the travel, the level
/// explored, the pick-up and a new game.
/// </summary>
public sealed class FarmRoles
{
    /// <summary>The roles every farm run asks.</summary>
    /// <param name="reader">Her, her gold and the monsters as the memory has them (no safe point).</param>
    /// <param name="act">The act's map: the difficulty played and which act it is.</param>
    /// <param name="traveler">The travel, and the act's town.</param>
    /// <param name="explorer">The level explored.</param>
    /// <param name="loot">The pick-up within a range.</param>
    /// <param name="newGames">A new game started (its monsters back).</param>
    public FarmRoles(GameReader reader, IActMap act, ITraveler traveler, ILevelExplorer explorer, IQuestLoot loot, INewGames newGames)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(newGames);
        (Reader, Act, Traveler, Explorer, Loot, NewGames) = (reader, act, traveler, explorer, loot, newGames);
    }

    /// <summary>The commands' bus: the journeys, the exploring and the pick-up are sent on it.</summary>
    public required Wolverine.IMessageBus Bus { get; init; }

    /// <summary>Her, her gold and the monsters as the memory has them (no safe point).</summary>
    public GameReader Reader { get; }

    /// <summary>The act's map: the difficulty played and which act it is.</summary>
    public IActMap Act { get; }

    /// <summary>The travel, and the act's town.</summary>
    public ITraveler Traveler { get; }

    /// <summary>The level explored.</summary>
    public ILevelExplorer Explorer { get; }

    /// <summary>The pick-up within a range.</summary>
    public IQuestLoot Loot { get; }

    /// <summary>A new game started (its monsters back).</summary>
    public INewGames NewGames { get; }

    /// <summary>Runs the farm runs' routines (.claude/rules/flow-and-interrupts.md); the one from DI shares the panel's tree.</summary>
    public Steps.Routines.RoutineRunner Runner { get; init; } = new();
}
