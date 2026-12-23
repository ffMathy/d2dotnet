using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Activities;

// Stage 69 (step 17) of the architecture's migration: what the levelling borrowed from the SampleBot's QuestRunner through the
// ILegacyLevelling seam, now the roles that do it, handed to the LevellingActivity together (as the ActQuestRoles are to
// the quests' services).

/// <summary>
/// The roles the levelling takes its steps with: them and the game's reads, the travel, the level explored, the way into
/// Tristram, the retreat and the portal it left, a new game and their points spent.
/// </summary>
public sealed class LevellingRoles
{
    /// <summary>The roles the levelling asks.</summary>
    /// <param name="reader">Them as the memory has them (no safe point).</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="traveler">The travel, and the act's town.</param>
    /// <param name="explorer">The level explored.</param>
    /// <param name="quests">The way into Tristram, through the Cairn Stones' portal.</param>
    /// <param name="retreat">The retreat to town, and the areas it keeps away from.</param>
    /// <param name="portals">The portal left standing in town, forgotten when it leads back to the danger.</param>
    /// <param name="newGames">A new game started.</param>
    /// <param name="points">Their stat and skill points spent.</param>
    public LevellingRoles(GameReader reader, HeartbeatPlayer player, ITraveler traveler, ILevelExplorer explorer, ILevellingQuests quests,
        Retreat retreat, PortalTracker portals, INewGames newGames, IPointSpender points)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(retreat);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(newGames);
        ArgumentNullException.ThrowIfNull(points);
        (Reader, Player, Traveler, Explorer, Quests, Retreat, Portals, NewGames, Points) =
            (reader, player, traveler, explorer, quests, retreat, portals, newGames, points);
    }

    /// <summary>The commands' bus: the journeys, the exploring and the pick-up are sent on it.</summary>
    public required Wolverine.IMessageBus Bus { get; init; }

    /// <summary>Them as the memory has them (no safe point).</summary>
    public GameReader Reader { get; }

    /// <summary>Them, read anew (a safe point: the heartbeat's guards run).</summary>
    public HeartbeatPlayer Player { get; }

    /// <summary>The travel, and the act's town.</summary>
    public ITraveler Traveler { get; }

    /// <summary>The level explored.</summary>
    public ILevelExplorer Explorer { get; }

    /// <summary>The way into Tristram, through the Cairn Stones' portal.</summary>
    public ILevellingQuests Quests { get; }

    /// <summary>The retreat to town, and the areas it keeps away from.</summary>
    public Retreat Retreat { get; }

    /// <summary>The portal left standing in town.</summary>
    public PortalTracker Portals { get; }

    /// <summary>A new game started.</summary>
    public INewGames NewGames { get; }

    /// <summary>What the field is played for, told that a level is cleared while one is; null: nobody is told.</summary>
    public FieldMode? Field { get; init; }

    /// <summary>Their stat and skill points spent.</summary>
    public IPointSpender Points { get; }

    /// <summary>The ordinary monsters of an area too low to give their experience at a level, none where one is not (<see cref="LevellingAreaSelector.TooLowIn"/>); null: all are fought.</summary>
    public Func<AreaId, int, IReadOnlyList<MonsterId>>? TooLow { get; init; }

    /// <summary>The experience at which a level begins and ends (<see cref="Data.GameDatabase.ExperienceOfLevel"/>), for the part of a level a trip gave; null: not known.</summary>
    public Func<int, (long From, long To)?>? LevelSpan { get; init; }

    /// <summary>The most packs with a leader a game puts in an area (<see cref="Data.LevelInfo.MostLeaderPacksIn"/>): with so many dead the character goes on to the next; null: every room is seen.</summary>
    public Func<AreaId, int>? MostLeaderPacks { get; init; }

    /// <summary>Their bag emptied of what is to be sold or stashed, when the character is in town before a round; null: the character goes out as the character is.</summary>
    public Func<CancellationToken, Task>? EmptyTheBag { get; init; }

    /// <summary>What the character stops for where the ordinary monsters are too low; null: all are fought.</summary>
    public Engagement? Engagement { get; init; }

    /// <summary>Where the reason is told that the character passes them by (the panel); null: only the log has it.</summary>
    public Diagnostics.IActivityReporter? Reporter { get; init; }

    /// <summary>Baal's waves fought where the character levels in the Throne of Destruction; null: it is explored as any area.</summary>
    public IWaveLevelling? Waves { get; init; }

    /// <summary>
    /// The bosses with a lair of their own (the Countess in the Tower Cellar's fifth level): where the character levels in one, its boss is
    /// found and killed too, for their drop, as Baal's waves are in the Throne. Empty: the lair is explored as any area.
    /// </summary>
    public IReadOnlyList<Farming.BossRunPreset> LairBosses { get; init; } = [];

    /// <summary>The fight with a lair's boss (<see cref="LairBosses"/>); null: none is fought for itself.</summary>
    public IBossFight? Bosses { get; init; }

    /// <summary>Their drop picked up after a lair's boss is dead; null: the walk's own pick-up only.</summary>
    public Interaction.IQuestLoot? Loot { get; init; }

    /// <summary>The levels cleared whole in this game, by the quests too (<see cref="NavigationMemory.ClearedLevels"/>): not levelled in; null: none known.</summary>
    public NavigationMemory? Cleared { get; init; }
}
