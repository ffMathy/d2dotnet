using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

/// <summary>
/// One part of what the overlay shows (.claude/rules/state-lifetimes.md: the SampleBot overlay's statics and Funcs
/// became contributors). Called on the overlay's thread once a frame (about 30 times a second) to fill its part of the
/// scene; what it learns between frames it takes from the automation's events. A contributor that throws leaves its part
/// out of that frame (a read while the game loads).
/// </summary>
/// <remarks>
/// The overlay's own: <see cref="Contributors.CharacterPanel"/> (the quest, the step and why, life and mana, the
/// character), <see cref="Contributors.WorldMarkers"/> (their halo and the monsters near them),
/// <see cref="Contributors.MovementTrace"/> (the path walked and the teleports), <see cref="Contributors.TargetLines"/>
/// (a line to where the character aims each kind of attack, its skill's icon at its end), <see cref="Contributors.ActQuests"/>
/// (the act's quests along the top) and <see cref="Contributors.EventFeed"/> (the last events worth a glance).
/// </remarks>
/// <example>
/// <code>
/// sealed class GoldMarker : IOverlayContributor
/// {
///     public void Contribute(OverlayContext context) =>
///         context.Scene.Step += $" ({context.Player?.TotalGold:N0} gold)";
/// }
/// services.AddSingleton&lt;IOverlayContributor, GoldMarker&gt;();
/// </code>
/// </example>
public interface IOverlayContributor
{
    /// <summary>Fills this contributor's part of <see cref="OverlayContext.Scene"/>.</summary>
    void Contribute(OverlayContext context);
}

/// <summary>One frame being made: the game as read for it, its time, and the scene to fill.</summary>
public sealed class OverlayContext
{
    /// <summary>A frame of <paramref name="scene"/> over <paramref name="state"/>.</summary>
    public OverlayContext(IGameState state, OverlayScene scene)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(scene);
        (State, Scene) = (state, scene);
    }

    /// <summary>The game, read afresh for each frame (each part once a frame however many contributors read it).</summary>
    public IGameState State { get; }

    /// <summary>The scene the frame draws.</summary>
    public OverlayScene Scene { get; }

    /// <summary>When the frame is drawn (UTC).</summary>
    public DateTime Now => Scene.Now;

    /// <summary>The main player, or null when none is read (no game, or a game loading).</summary>
    public MainPlayer? Player => State is CachedGameState cached ? cached.PlayerOrNull : State.Snapshot.Player;
}
