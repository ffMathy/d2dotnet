namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the town visit's pipeline (Activities.TownRoutine) moved at
// stage 37, before what a visit begins and ends with: whether she stands in her act's town (Bot.Town, the act's), whether
// her corpse lies there (the full visit then, not the quick one) and the close of the visit (TownChores.Run's finally:
// the dialog, the panels and the cursor cleared), which stay the SampleBot's (stage 38 moved the town services, not these: the close is the visit's
// TownChores, with the sale and the mercenary of stage 39).
// The SampleBot implements it; it goes when the last of these moves.

/// <summary>What the town visit still borrows from the SampleBot's bot: where she is, and the close of a visit.</summary>
public interface ILegacyTown
{
    /// <summary>True when she stands in the town of her act.</summary>
    bool InTown { get; }

    /// <summary>True when her corpse lies in town (a run stopped while she was dead).</summary>
    bool CorpseInTown { get; }

    /// <summary>Ends a visit, whatever happened in it: the dialog closed, the panels closed, the cursor cleared.</summary>
    Task EndVisitAsync(CancellationToken cancellationToken = default);
}
