using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Migration;

// Stage 37 of docs/architecture.md: the town visit is the library's TownRoutine over the bot's town tasks (TownTasks.cs);
// what the routine still borrows from the bot (whether she is in town, her corpse there, the close of a visit) is the seam
// ILegacyTown, implemented here.
internal sealed partial class Bot : ILegacyTown
{
    private TownTasks? _townTasks;

    /// <summary>The town tasks, their state and the visit's routine.</summary>
    public TownTasks TownTasks => _townTasks ??= new TownTasks(this);

    /// <summary>The town visit: the steps of a profile in order (TownChores.Run, moved).</summary>
    public TownRoutine TownRoutine => TownTasks.Routine;

    /// <summary>A town visit of <paramref name="profile"/>, clicking through <paramref name="ui"/> (the bot's when null).</summary>
    public async Task<TownContext> VisitTownAsync(TownVisitProfile profile, GameUi? ui = null, CancellationToken cancellationToken = default) => await TownTasks.VisitAsync(profile, ui ?? Ui, cancellationToken: cancellationToken);

    // TownChores.Run's first check (the act's town, Bot.Town).
    bool ILegacyTown.InTown => Player().Area == Town;

    // TownChores.Run's quick visit, not with her corpse in town.
    bool ILegacyTown.CorpseInTown => TownTasks.Current.Chores.CorpseInTown();

    // TownChores.Run's finally.
    async Task ILegacyTown.EndVisitAsync(CancellationToken cancellationToken) => await TownTasks.Current.Chores.EndVisitAsync(cancellationToken: cancellationToken);
}
