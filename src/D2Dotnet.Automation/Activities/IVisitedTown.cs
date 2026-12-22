namespace D2Dotnet.Automation.Activities;

// Stage 69 (step 19) of the architecture's migration: what the visit's pipeline (TownRoutine) asks of the town round its steps, which
// was the ILegacyTown seam the SampleBot's bot implemented. The Town.TownVisitEnds does it; the TownTasks, which know the
// panels of the visit under way, give it to the routine. A role, so the routine's tests and the golden town visits run a
// profile without the game's clicks.

/// <summary>The town as a visit finds it and leaves it: whether the character is there, their corpse there, and the close of a visit.</summary>
/// <remarks>
/// The default is private to <see cref="TownTasks"/>, over <see cref="D2Dotnet.Automation.Town.TownVisitEnds"/>; a
/// <see cref="TownRoutine"/> of your own is given one of its own.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IVisitedTown"/></example>
public interface IVisitedTown
{
    /// <summary>True when the character stands in the town of their act.</summary>
    bool InTown { get; }

    /// <summary>True when their corpse lies in town (a run stopped while the character was dead).</summary>
    bool CorpseInTown { get; }

    /// <summary>Ends a visit, whatever happened in it: the dialog closed, the panels closed, the cursor cleared.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task EndVisitAsync(CancellationToken cancellationToken = default);
}
