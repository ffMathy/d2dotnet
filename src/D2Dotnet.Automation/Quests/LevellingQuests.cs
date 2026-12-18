using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Quests.Act1;
using D2Dotnet.Automation.Quests.Act5;

namespace D2Dotnet.Automation.Quests;

// Stage 69 (step 17) of the architecture's migration: the SampleBot's QuestRunner's ILegacyLevelling.QuestDone and EnterTristramAsync
// (Quests.cs), moved verbatim. The list they looked the quests up in is the QuestCatalog's (the two activities the runner
// placed beside it, the gold farming and the Countess runs, count by no quest, so the answers are the same).

/// <summary>The <see cref="ILevellingQuests"/> over the quests of a <see cref="QuestCatalog"/>.</summary>
public sealed class LevellingQuests : ILevellingQuests
{
    private readonly QuestCatalog _catalog;
    private readonly ActivityContext _context;

    /// <summary>The quests of <paramref name="catalog"/>, their checks asked with <paramref name="context"/>.</summary>
    public LevellingQuests(QuestCatalog catalog, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(context);
        (_catalog, _context) = (catalog, context);
    }

    // The quest list's checks as GuideAreas and PalaceOpen asked them.
    /// <inheritdoc/>
    public bool QuestDone(QuestId quest) => quest switch
    {
        QuestId.Act1TheSearchForCain => _catalog.All.OfType<SearchForCain>().First().IsDone(_context),
        QuestId.Act5EveOfDestruction => _catalog.All.OfType<EveOfDestruction>().All(q => q.IsDone(_context)),
        _ => _catalog.All.Any(a => a is IQuestActivity q && q.Quest == quest && a.IsDone(_context)),
    };

    /// <inheritdoc/>
    public Task EnterTristramAsync(CancellationToken cancellationToken = default) =>
        _catalog.All.OfType<SearchForCain>().First().EnterTristramAsync(cancellationToken);
}
