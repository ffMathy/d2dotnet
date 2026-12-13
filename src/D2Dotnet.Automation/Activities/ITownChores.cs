namespace D2Dotnet.Automation.Activities;

// Stage 69 (step 18) of docs/architecture.md: TEMPORARY SCAFFOLDING, deleted at step 19. The town tasks (TownTasks) moved
// into the library before the chores that are more than a call of a service (the SampleBot's TownChores: the gear worn, the
// sale, the keys, the packing, the missing gear, the arrows, the weapon swap); these are the TownChores members the tasks
// and the visit's ends call, so the list compiles here first. No seam of the Migration namespace: it lives for one step.
// The comments on the members are TownChores'.

/// <summary>The chores of one town visit that are still the host's (temporary: gone once they move beside the tasks).</summary>
public interface ITownChores
{
    /// <summary>True when her corpse lies in town (a run stopped while she was dead: the next one played on naked).</summary>
    bool CorpseInTown();

    /// <summary>Her corpse lying in town picked up.</summary>
    Task PickUpCorpseInTownAsync(CancellationToken cancellationToken = default);

    /// <summary>Sells the carried items that are not kept, worn, supplies or upgrades, at the town's vendor.</summary>
    Task SellAsync(CancellationToken cancellationToken = default);

    /// <summary>True when items are still unidentified (the tome was empty until the scrolls just bought).</summary>
    bool HasLeftoversToIdentify();

    /// <summary>The leftovers identified and sold.</summary>
    Task IdentifyLeftoversAsync(CancellationToken cancellationToken = default);

    /// <summary>The quick visit announced in the log (back from a hit-and-run fight, healed already).</summary>
    void AnnounceQuickVisit();

    /// <summary>The end of a visit, whatever happened in it: the dialog, the panels, the cursor.</summary>
    Task EndVisitAsync(CancellationToken cancellationToken = default);
}
