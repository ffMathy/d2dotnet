using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot: what a town visit begins and ends with,
// TownChores' (their corpse in town and its pick-up, the quick visit announced, the close of a visit, the old Run's finally)
// and, with whether the character is in their act's town, the ILegacyTown seam's, which the bot implemented. What they asked of the bot
// is given to it: the reader, their corpse's recovery and the town's roles (them, the act's town, the dialog and the panels
// closed, the cursor cleared). The visit's panels' clicks are passed in. The log lines go through ILogger in the same words.

/// <summary>What a town visit begins with (where the character is, their corpse in town) and how it ends (the dialog, the panels, the cursor).</summary>
public sealed partial class TownVisitEnds
{
    private readonly GameReader _reader;
    private readonly CorpseRecovery _corpses;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The ends of the town visits.</summary>
    /// <param name="reader">The corpses read.</param>
    /// <param name="corpses">Their corpse picked up.</param>
    /// <param name="roles">Them, the act's town, the dialog and the panels closed, the cursor cleared.</param>
    /// <param name="logger">The log lines.</param>
    public TownVisitEnds(GameReader reader, CorpseRecovery corpses, TownServiceRoles roles, ILogger<TownVisitEnds>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _corpses, _roles) = (reader, corpses, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The wish list gone over anew at a visit's start, when a runeword was made, and at its end; null: none is kept.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>What wanted items were put down for want of room: fetched at the end of a visit, when the stash has taken the rest; null: none are known.</summary>
    public WantedGuard? Guard { get; init; }

    /// <summary>What the character is looking for worked out again: their runes, gear or level may have changed.</summary>
    public void RefreshWishes() => Wishes?.Refresh();

    // (TownChores.Run's first check, the act's town: Bot.Town, the Traveler's.)
    /// <summary>True when the character stands in the town of their act.</summary>
    public bool InTown => _roles.Player.Player().Area == _roles.Town;

    /// <summary>True when their corpse lies in town (a run stopped while the character was dead: the next one played on naked).</summary>
    public bool CorpseInTown => _reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Their corpse lying in town picked up.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> PickUpCorpseInTownAsync(CancellationToken cancellationToken = default)
    {
        // Their corpse lying in town (a run stopped while the character was dead: the next one played on naked) picked up first.
        Log(_logger, "Their corpse lies in town: picking it up.");
        await _corpses.PickUpAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return !CorpseInTown;
    }

    /// <summary>The quick visit announced in the log (back from a hit-and-run fight, healed already).</summary>
    public void AnnounceQuickVisit() =>
        Log(_logger, "A quick town visit: the belt refilled, then back to the fight.");

    /// <summary>The end of a visit, whatever happened in it (the old Run's finally): the dialog, the panels, the cursor.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task EndVisitAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (What goes down now too: the character may leave the game before the next visit.)
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await FetchPutDownAsync(Guard?.TakePutDown(), cancellationToken).ConfigureAwait(false);
        RefreshWishes();
    }

    // What was put down in town for want of room, fetched with room made for it in the stash, and never walked away from unnoticed: it is lost with the game. (Tal Rasha's belt lay in Harrogath through a whole town
    // visit, and was lost with the game: run4118 22:43:50-22:51:20, 25 December 2026.)
    private async Task FetchPutDownAsync(IReadOnlySet<UnitId>? down, CancellationToken cancellationToken)
    {
        if (down is null || down.Count == 0 || !InTown)
            return;
        var me = _roles.Player.Player().Position;
        if (_reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && down.Contains(i.Id)).ToList() is not { Count: > 0 } lying)
            return;
        Log(_logger, $"Put down before for want of room, fetched now: {string.Join(", ", lying.Select(WantedGuard.NameOf))}.");
        // (The bag as full as when it went down: a Spirit sword was "fetched" so and left lying; run4481 02:06:50, 30 December 2026.)
        await _roles.Bus.InvokeAsync<bool>(new ParkInStash(lying, new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false);
        me = _roles.Player.Player().Position;
        await _roles.Bus.InvokeAsync(new Interaction.PickUpNearby((int)Math.Ceiling(lying.Max(i => i.Position.DistanceTo(me)))), cancellationToken).ConfigureAwait(false);
        var left = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && lying.Any(l => l.Id == i.Id)).Select(WantedGuard.NameOf).ToList();
        if (left.Count > 0)
            _roles.Proof.Failure($"Could not fetch what was put down in town: {string.Join(", ", left)}.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
