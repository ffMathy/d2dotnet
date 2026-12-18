using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 7) of the architecture's migration: what the retreat, the death and the corpse's pickup ask of the travel, which
// they asked of the SampleBot's bot through ILegacyRetreat and ILegacyDeath (Bot.Town, Bot.TravelToAsync and the act
// map's HasRouteToTown, all the Traveler's or over the act it reads). A role, so the survival roles take the travel late
// (Lazy: the travel's legs portal home, start a new game and talk to NPCs, which come back to the retreat and the death)
// and their tests a fake of it.

/// <summary>The travel as the survival roles see it: the act's town, the way there on foot, and the journey.</summary>
/// <remarks>
/// Default <see cref="Traveler"/>, which asks its <see cref="ITravelLeg"/>s in order. One of your own, registered
/// before <c>AddD2Automation</c>, reaches what asks for the interface; the services that use more of the class keep
/// the library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ITraveler"/></example>
public interface ITraveler
{
    /// <summary>The act's town.</summary>
    AreaId Town { get; }

    /// <summary>True when the act's map has a way on foot from <paramref name="from"/> to the town.</summary>
    bool HasRouteToTown(AreaId from);

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// Goes to <paramref name="target"/> in her level as a traveller (by teleport where she can, past the packs; fighting
    /// only what hems her in), until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.
    /// </summary>
    // (Stage 69, step 15: the SampleBot's Bot.GoToAsync, which the quests asked through ILegacyQuestSteps.)
    Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="ITraveler"/> whose journey is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="ITraveler"/> shipped, so the routine is this interface's (the <see cref="Traveler"/> is one). What travels
/// as part of something larger (a retreat to town) nests it through <see cref="Journeys.To"/>, so "going to …" and each
/// hop show under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ITravelerSteps"/></example>
public interface ITravelerSteps : ITraveler
{
    /// <summary><see cref="ITraveler.TravelToAsync"/> as a routine.</summary>
    /// <param name="area">Where to.</param>
    /// <param name="fight">Whether what comes near on the way is fought.</param>
    Routine TravelTo(AreaId area, bool fight = true);

    /// <summary><see cref="ITraveler.GoToAsync"/> as a routine: the walk nested, named by <paramref name="what"/>.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What she goes to, as a player says it.</param>
    /// <param name="until">Ends the way once it holds.</param>
    Routine GoTo(Point target, int arriveWithin, string what, Func<bool>? until = null);
}

/// <summary>Journeys as routines, of any <see cref="ITraveler"/>.</summary>
public static class Journeys
{
    /// <summary>The journey to <paramref name="area"/>: <paramref name="traveler"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="traveler">Who travels.</param>
    /// <param name="area">Where to.</param>
    /// <param name="fight">Whether what comes near on the way is fought.</param>
    public static Routine To(ITraveler traveler, AreaId area, bool fight = true)
    {
        ArgumentNullException.ThrowIfNull(traveler);
        return traveler is ITravelerSteps steps
            ? steps.TravelTo(area, fight)
            : Routines.Do($"going to {area}", cancellationToken => traveler.TravelToAsync(area, fight, cancellationToken));
    }

    /// <summary>The way to <paramref name="target"/> as a traveller: <paramref name="traveler"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="traveler">Who goes.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What she goes to, as a player says it.</param>
    /// <param name="until">Ends the way once it holds.</param>
    public static Routine GoTo(ITraveler traveler, Point target, int arriveWithin, string what, Func<bool>? until = null)
    {
        ArgumentNullException.ThrowIfNull(traveler);
        return traveler is ITravelerSteps steps
            ? steps.GoTo(target, arriveWithin, what, until)
            : Routines.Do($"going to {what}", cancellationToken => traveler.GoToAsync(target, arriveWithin, until, cancellationToken));
    }
}
