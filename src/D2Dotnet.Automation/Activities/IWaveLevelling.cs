namespace D2Dotnet.Automation.Activities;

/// <summary>Levelling on Baal's waves: fought until the last is beaten, his portal never taken.</summary>
public interface IWaveLevelling
{
    /// <summary>In the Throne of Destruction: his waves fought until they are beaten, or <paramref name="until"/>.</summary>
    /// <param name="until">Stops early (the level reached).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task LevelOnWavesAsync(Func<bool> until, CancellationToken cancellationToken = default);
}
