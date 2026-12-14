using System.Globalization;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// <see cref="IGameOffsetsStore"/> in <c>offsets\&lt;build&gt;.txt</c> (the build's timestamp in eight hex digits,
/// the text of <see cref="GameOffsets.ToText"/>), as the SampleBot's OffsetCache kept it.
/// </summary>
public sealed class GameOffsetsFileStore(DataFolder folder) : IGameOffsetsStore
{
    private string FileOf(uint build) => folder.PathOf(Path.Combine("offsets", build.ToString("X8", CultureInfo.InvariantCulture) + ".txt"));

    /// <inheritdoc/>
    public GameOffsets? Load(uint build) => File.Exists(FileOf(build)) ? GameOffsets.Parse(File.ReadAllText(FileOf(build))) : null;

    /// <inheritdoc/>
    public void Save(uint build, GameOffsets offsets) => DataFolder.WriteAllText(FileOf(build), offsets.ToText());
}
