using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration: the SampleBot's CorpseGuard (the marker, the gear remembered, the check after a
// pickup), moved verbatim over the ICorpseStore (corpse-pending.txt and gear.txt, still one for the bot, not per
// character: that fix is its own behaviour: commit, section 8.2). The recovery at the start of a run is DeathRecovery's
// (it needs the new game); the pickup itself was still the SampleBot's then (Bot.PickUpCorpse: a walk and a click).
// Stage 62: PickedUpAsync, its wait for the gear to show awaited.
// Stage 69 (step 7): ILegacyDeath retired: the pickup is the CorpsePickup's (taken late: it tells this recovery when the
// corpse is picked up), the failure the ProofTrail's (Bot.Failure forwarded to it).

/// <summary>
/// Never losing the gear on their corpse (.claude/rules/roles-and-registration.md). A death leaves a marker on disk (when, where,
/// and the gear the character wore), so a run stopped or killed while the corpse lies anywhere is caught by the next one; after a
/// pickup their gear is checked against what the character wore.
/// </summary>
public sealed partial class CorpseRecovery
{
    private readonly ICorpseStore _store;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly Lazy<ICorpsePickup> _pickup;
    private readonly ProofTrail _proof;
    private readonly ILogger _logger;

    /// <summary>The corpse's marker in <paramref name="store"/>, their gear read through <paramref name="reader"/>.</summary>
    /// <param name="store">The marker and the gear remembered (on disk).</param>
    /// <param name="reader">The game's memory: the corpses, their gear.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="pickup">The pickup (late: it tells this recovery when the corpse is picked up).</param>
    /// <param name="proof">A gear lost logged as a failure, with its picture.</param>
    /// <param name="logger">The log lines.</param>
    public CorpseRecovery(ICorpseStore store, GameReader reader, IGameClock clock, Lazy<ICorpsePickup> pickup, ProofTrail proof,
        ILogger<CorpseRecovery>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(pickup);
        ArgumentNullException.ThrowIfNull(proof);
        (_store, _reader, _clock, _pickup, _proof) = (store, reader, clock, pickup, proof);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True while a corpse of theirs is waiting to be picked up (in this run or one before).</summary>
    public bool Pending => _store.Pending;

    /// <summary>The marker's first line (when and where the character died).</summary>
    public string PendingDescription => _store.PendingLines().First();

    /// <summary>True when a corpse lies in the game (in town after a new game).</summary>
    public bool CorpseHere => _reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Picks up their corpse when one lies near.</summary>
    // (Stage 64: awaited, as the pickup walks and clicks through the library's async steps.)
    public Task PickUpAsync(CancellationToken cancellationToken = default) => _pickup.Value.PickUpCorpseAsync(cancellationToken);

    /// <summary>The marker taken away (its corpse is gone: the gear is lost).</summary>
    public void ForgetPending() => _store.ClearPending();

    /// <summary>What the character wears, remembered (on disk) to check a picked-up corpse against.</summary>
    public void RememberGear()
    {
        if (_reader.ReadMainPlayer() is not { } player || (player.GetStat(StatId.Life) ?? 0) == 0)
            return;
        var gear = Gear();
        // (Naked is no gear to remember: the character may stand there just before picking up their corpse.)
        if (gear.Count == 0)
            return;
        _store.RememberGear(string.Join('\n', gear));
    }

    /// <summary>The guard that saw their experience before and after their death; null: what it cost is not told.</summary>
    public DeathGuard? Deaths { get; init; }

    /// <summary>The character died: the marker written (where, when, and the gear remembered) before anything else happens.</summary>
    public void Died(AreaId area)
    {
        if (Pending)
            return;
        var gear = _store.RememberedGear();
        _store.MarkPending($"{_clock.Time.GetLocalNow():yyyy-MM-dd HH:mm:ss} in {area}\n{gear}");
        Log(_logger, $"A corpse to pick up (died in {area}): marked until it is.");
    }

    /// <summary>The corpse picked up: their gear checked against what the character wore before dying, and the marker gone.</summary>
    public async Task PickedUpAsync(CancellationToken cancellationToken = default)
    {
        if (!Pending)
            return;
        var before = _store.PendingLines().Skip(1).Where(l => l.Length > 0).ToList();
        List<string> Missing(List<string> worn)
        {
            var left = before.ToList();
            foreach (var item in worn)
                left.Remove(item);
            return left;
        }

        // (Until all the character wore is worn again; a second, the fixed wait it was, caps it: what is still missing then is told.)
        await _clock.UntilAsync(() => Missing(Gear()).Count == 0, TimeSpan.FromSeconds(1), "CorpseGuard.PickedUp", cancellationToken).ConfigureAwait(false);
        var now = Gear();
        var missing = Missing(now);
        if (missing.Count > 0)
            _proof.Failure($"The corpse is picked up, but the character does not wear {string.Join(", ", missing)} again (worn now: {string.Join(", ", now)}).");
        else
            Log(_logger, $"The corpse is picked up: all their gear is back ({now.Count} items).");
        // (What the death cost, measured: the guides say three quarters of it come back with the corpse.)
        if (Deaths?.Experience is { BeforeDeath: > 0 } cost && _reader.ReadMainPlayer()?.Experience is { } back)
            Log(_logger, $"Experience: {cost.BeforeDeath:N0} before the death, {cost.AfterDeath:N0} after it, {back:N0} with the corpse picked up: "
                + (back < cost.BeforeDeath ? $"{(long)cost.BeforeDeath - back:N0} lost for good." : "more than before it by now."));
        _store.ClearPending();
        RememberGear();
    }

    private List<string> Gear() =>
        _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped)
            .Select(i => $"{i.Quality} {i.Class}").OrderBy(s => s).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
