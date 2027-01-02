using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 3) of the architecture's migration: the SampleBot's Bot.Surroundings (Bot.Fight.cs) moved here verbatim,
// reading the enemies through the World's MonsterQueries and the missiles through the game's reader, as the bot did.

/// <summary>What is round a spot: the monsters and missiles near it, for finding out what hurt them.</summary>
public sealed class SceneDescriber
{
    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;

    /// <summary>Describes what <paramref name="reader"/> reads, the enemies told by <paramref name="monsters"/>.</summary>
    /// <param name="reader">The missiles in flight.</param>
    /// <param name="monsters">Which monsters near a spot are enemies.</param>
    public SceneDescriber(GameReader reader, MonsterQueries monsters)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        (_reader, _monsters) = (reader, monsters);
    }

    /// <summary>
    /// The monsters (kind, rank, mods, mode, distance) and missiles within 12 of a spot, and farther off those who blow up corpses, for finding out what hurt them.
    /// </summary>
    /// <param name="at">The spot, in subtiles.</param>
    public string Surroundings(Point at) =>
        "near: " + string.Join("; ", _monsters.Enemies(at, 12).Take(10).Select(m =>
            $"{m.Class} {m.Type} mods [{string.Join(",", m.Mods)}] mode {m.Mode} at {at.DistanceTo(m.Position):F0}"))
        + string.Concat(_monsters.Enemies(at, 80).Where(m => at.DistanceTo(m.Position) > 12 && _monsters.BlowsUpCorpses(m) > 0)
            .Select(m => $"; farther off, who blows up corpses: {m.Class} at {at.DistanceTo(m.Position):F0}"))
        + "; missiles: " + string.Join(", ", _reader.ReadMissiles().Where(m => at.DistanceTo(m.Position) <= 12)
            .Select(m => $"{m.Name ?? m.Class.ToString()} ({m.Element}) at {at.DistanceTo(m.Position):F0}")) + ".";
}
