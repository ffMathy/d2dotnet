using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Migration;
using Microsoft.Extensions.DependencyInjection;

// Stage 37 of docs/architecture.md: the town visit is the library's TownRoutine over its town tasks
// (Activities.TownTasks, the library's since stage 69's step 18, hand-built here as the services they take are);
// what the routine still borrows from the bot (whether she is in town, her corpse there, the close of a visit) is the seam
// ILegacyTown, implemented here.
internal sealed partial class Bot : ILegacyTown
{
    /// <summary>The town tasks and the visit's routine (stage 69, step 18: the library's, the chores left here made one a visit).</summary>
    public TownTasks TownTasks => field ??= new TownTasks(
        new TownTaskRoles(Repairs, Mercenaries, BaseHunter, Identifier, Stash, CubeUpgrades, RunewordCrafter, Restock, Gold, Corpses, Runewords, Loot,
            QuestWeapons, BeltRefiller, Npcs, QuestServices, GearWearer, GearShopper, InventoryPacker, BeltStocker, TownSeller),
        ui => new TownChores(this, ui), NewUi, this, BotDiagnostics.Reporter, TownVisitState);

    /// <summary>What the town visits keep between them: the mercenary's kind, whether he is dead (stage 69, step 18: the provider's).</summary>
    public TownVisitState TownVisitState => field ??= _services.GetRequiredService<TownVisitState>();

    /// <summary>A town visit of <paramref name="profile"/>, clicking through <paramref name="ui"/> (the bot's when null).</summary>
    public async Task<TownContext> VisitTownAsync(TownVisitProfile profile, GameUi? ui = null, CancellationToken cancellationToken = default) => await TownTasks.VisitAsync(profile, ui ?? Ui, cancellationToken: cancellationToken);

    // TownChores.Run's first check (the act's town, Bot.Town).
    bool ILegacyTown.InTown => Player().Area == Town;

    // TownChores.Run's quick visit, not with her corpse in town.
    bool ILegacyTown.CorpseInTown => TownTasks.Current.Chores.CorpseInTown();

    // TownChores.Run's finally.
    async Task ILegacyTown.EndVisitAsync(CancellationToken cancellationToken) => await TownTasks.Current.Chores.EndVisitAsync(cancellationToken: cancellationToken);
}
