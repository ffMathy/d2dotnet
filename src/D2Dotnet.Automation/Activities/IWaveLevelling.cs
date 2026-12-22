namespace D2Dotnet.Automation.Activities;

/// <summary>Levelling on Baal's waves: fought until the last is beaten, their portal never taken.</summary>
/// <remarks>The default is <see cref="Quests.Act5.BaalWavesTactic"/>; the levelling activity asks it once Baal's waves are
/// the best place for them to level.</remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IWaveLevelling"/></example>
public interface IWaveLevelling
{
    /// <summary>In the Throne of Destruction: their waves fought until they are beaten, or <paramref name="until"/>.</summary>
    /// <param name="until">Stops early (the level reached).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task LevelOnWavesAsync(Func<bool> until, CancellationToken cancellationToken = default);
}
