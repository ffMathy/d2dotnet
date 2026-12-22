using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>The cinematics skipped: an act's closing one, the arrival in a new act, and the end.</summary>
/// <remarks>
/// Default <see cref="Cinematics"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="ICinematics"/></example>
public interface ICinematics
{
    /// <summary>Waits up to <paramref name="seconds"/> to be in <paramref name="area"/> (or <paramref name="done"/>), skipping a cinematic on the way; true when the character is.</summary>
    Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds = 300, Func<bool>? done = null, CancellationToken cancellationToken = default);

    /// <summary>The cinematics on arrival in a new act skipped.</summary>
    Task SkipArrivalAsync(CancellationToken cancellationToken = default);

    /// <summary>The end cinematic skipped (Esc, out of the game), for up to <paramref name="limit"/>.</summary>
    Task SkipEndAsync(TimeSpan limit, CancellationToken cancellationToken = default);
}
