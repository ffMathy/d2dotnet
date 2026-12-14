namespace D2Dotnet.Memory;

/// <summary>
/// Keeps the offsets a scan found, one entry per game build (<see cref="GameProcess.ReadBuildTimestamp"/>), for
/// <see cref="GameOffsets.LoadOrScan"/>. The running game keeps part of its code unreadable, and which part changes
/// while it runs, so a later scan can miss a pattern an earlier one found: a build's offsets found once are kept.
/// </summary>
public interface IGameOffsetsStore
{
    /// <summary>The offsets kept for <paramref name="build"/>, or null when there are none.</summary>
    GameOffsets? Load(uint build);

    /// <summary>Keeps <paramref name="offsets"/> for <paramref name="build"/>.</summary>
    void Save(uint build, GameOffsets offsets);
}
