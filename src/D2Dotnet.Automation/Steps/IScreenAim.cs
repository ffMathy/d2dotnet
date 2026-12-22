using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Stage 69 of the architecture's migration (step 2): the aim of the SampleBot's Bot (Bot.Core's Aim, Bot.Monsters' AimHeightFor
// and ILegacyAttack.AimHeightFor's rule) behind one role. The Windows implementation is
// D2Dotnet.Automation.Windows.GameWindowAim: the game window's projection, the aim told through IGameInput.AimAt (the
// hook answers the game's cursor reads with it; the real pointer never moves).

/// <summary>Where on the screen a point of the world is, and the next click or key aimed there.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>GameWindowAim</c>, registered with the attached game. A unit is
/// clicked through <see cref="IUnitClicks"/> or <see cref="IUnitTargeter"/>, not by this aim.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IScreenAim"/></example>
public interface IScreenAim
{
    /// <summary>
    /// Aims the next click or key at <paramref name="target"/>, <paramref name="aimHeight"/> pixels above its feet, and
    /// returns where that is on screen; off screen or over the bottom panel, at the same direction, closer.
    /// </summary>
    /// <param name="player">Where the character stands (world subtiles).</param>
    /// <param name="target">The point aimed at (world subtiles).</param>
    /// <param name="aimHeight">How far above the point, in pixels.</param>
    (int X, int Y) Aim(Point player, Point target, int aimHeight);

    /// <summary>Where <paramref name="target"/> is on screen, <paramref name="aimHeight"/> pixels above it; nothing is aimed.</summary>
    /// <param name="player">Where the character stands (world subtiles).</param>
    /// <param name="target">The point (world subtiles).</param>
    /// <param name="aimHeight">How far above the point, in pixels.</param>
    (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0);

    /// <summary>
    /// The height above its feet to aim at <paramref name="monster"/>: with the game's hovered unit held by the bot, the
    /// window's own (the cast goes at the unit by its id); without it, the one found to put the monster under the cursor.
    /// </summary>
    /// <param name="monster">The monster.</param>
    int AimHeightFor(Monster monster);
}
