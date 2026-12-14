namespace D2Dotnet.Automation.Persistence;

/// <summary>How the HD interface was found to be laid out in a window size: the scale's index and where inside a button to click.</summary>
/// <param name="ScaleIndex">The index of the scale among those tried.</param>
/// <param name="InsideX">Where inside a button to click, across (reference pixels from its position).</param>
/// <param name="InsideY">Where inside a button to click, down.</param>
public readonly record struct UiCalibration(int ScaleIndex, int InsideX, int InsideY);

/// <summary>The interface's calibration of each window size, kept between runs.</summary>
/// <remarks>
/// Default <see cref="UiCalibrationFileStore"/>, a file in the <see cref="DataFolder"/>. Register one of your own
/// before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IUiCalibrationStore"/></example>
public interface IUiCalibrationStore
{
    /// <summary>
    /// The calibration of a window <paramref name="width"/> by <paramref name="height"/> (client area).
    /// </summary>
    /// <exception cref="IOException">There is none (the file is not there) or it cannot be read.</exception>
    /// <exception cref="FormatException">It does not parse.</exception>
    /// <exception cref="IndexOutOfRangeException">It has fewer than three numbers.</exception>
    UiCalibration Load(int width, int height);

    /// <summary>Keeps <paramref name="calibration"/> for the window size.</summary>
    void Save(int width, int height, UiCalibration calibration);
}

/// <summary>
/// <see cref="IUiCalibrationStore"/> in <c>ui-&lt;width&gt;x&lt;height&gt;.txt</c>, "scale index;inside x;inside y",
/// as the SampleBot's GameUi kept it.
/// </summary>
public sealed class UiCalibrationFileStore(DataFolder folder) : IUiCalibrationStore
{
    private string FileOf(int width, int height) => folder.PathOf($"ui-{width}x{height}.txt");

    /// <inheritdoc/>
    public UiCalibration Load(int width, int height)
    {
        var parts = File.ReadAllText(FileOf(width, height)).Split(';').Select(int.Parse).ToArray();
        return new UiCalibration(parts[0], parts[1], parts[2]);
    }

    /// <inheritdoc/>
    public void Save(int width, int height, UiCalibration calibration) =>
        DataFolder.WriteAllText(FileOf(width, height), $"{calibration.ScaleIndex};{calibration.InsideX};{calibration.InsideY}");
}
