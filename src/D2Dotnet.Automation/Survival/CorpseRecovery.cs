using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration: the SampleBot's CorpseGuard (the marker, the gear remembered, the check after a
// pickup), moved verbatim as it was. The recovery at the start of a run is DeathRecovery's
// (it needs the new game); the pickup itself was still the SampleBot's then (Bot.PickUpCorpse: a walk and a click).
// Stage 62: PickedUpAsync, its wait for the gear to show awaited.
// Stage 69 (step 7): ILegacyDeath retired: the pickup is the CorpsePickup's (taken late: it tells this recovery when the
// corpse is picked up), the failure the ProofTrail's (Bot.Failure forwarded to it).

/// <summary>
/// Never losing the gear on their corpse (.claude/rules/roles-and-registration.md). A death is kept in mind (when, where, and the
/// gear the character wore) until the corpse is picked up, and their gear is checked against what they wore then. A bot started while one lies anywhere
/// sees it by the character, who wears nothing at all.
/// </summary>
public sealed partial class CorpseRecovery
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly Lazy<ICorpsePickup> _pickup;
    private readonly ProofTrail _proof;
    private readonly ILogger _logger;

    /// <summary>The corpses, their gear read through <paramref name="reader"/>.</summary>
    /// <param name="reader">The game's memory: the corpses, their gear.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="pickup">The pickup (late: it tells this recovery when the corpse is picked up).</param>
    /// <param name="proof">A gear lost logged as a failure, with its picture.</param>
    /// <param name="logger">The log lines.</param>
    public CorpseRecovery(GameReader reader, IGameClock clock, Lazy<ICorpsePickup> pickup, ProofTrail proof,
        ILogger<CorpseRecovery>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(pickup);
        ArgumentNullException.ThrowIfNull(proof);
        (_reader, _clock, _pickup, _proof) = (reader, clock, pickup, proof);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    // When and where the character died, while the corpse waits; the gear worn then, and the gear last seen worn.
    private string? _died;
    private List<string> _lost = [];
    private List<string>? _worn;

    /// <summary>True while a corpse of theirs is waiting to be picked up.</summary>
    public bool Pending => _died is not null || FoundBare();

    /// <summary>When and where the character died; empty when none waits.</summary>
    public string PendingDescription => Pending ? _died! : "";

    // The first look at the character since the bot started: one who carries things and wears none of any kind left them on a corpse. (What they carry is
    // asked too: nothing at all is a game not read yet.)
    private bool FoundBare()
    {
        if (_worn is not null || _reader.ReadMainPlayer() is null || _reader.ReadInventory().Items is not { Count: > 0 } items)
            return false;
        _worn = Gear();
        if (items.Any(i => i.Location == ItemLocation.Equipped))
            return false;
        _died = "before the bot started";
        Log(_logger, "The character wears nothing at all: there is a corpse to pick up.");
        return true;
    }

    /// <summary>True when a corpse lies in the game (in town after a new game).</summary>
    public bool CorpseHere => _reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Picks up their corpse when one lies near.</summary>
    // (Stage 64: awaited, as the pickup walks and clicks through the library's async steps.)
    public Task PickUpAsync(CancellationToken cancellationToken = default) => _pickup.Value.PickUpCorpseAsync(cancellationToken);

    /// <summary>The corpse is gone and the gear lost: it is waited for no more.</summary>
    public void ForgetPending() => _died = null;

    /// <summary>What the character wears, remembered to check a picked-up corpse against.</summary>
    public void RememberGear()
    {
        if (_reader.ReadMainPlayer() is not { } player || (player.GetStat(StatId.Life) ?? 0) == 0)
            return;
        var gear = Gear();
        // (Naked is no gear to remember: the character may stand there just before picking up their corpse.)
        if (gear.Count == 0)
            return;
        _worn = gear;
    }

    /// <summary>The guard that saw their experience before and after their death; null: what it cost is not told.</summary>
    public DeathGuard? Deaths { get; init; }

    /// <summary>The character died: kept in mind (where, when, and the gear worn) until the corpse is picked up.</summary>
    public void Died(AreaId area)
    {
        if (Pending)
            return;
        _died = $"{_clock.Time.GetLocalNow():yyyy-MM-dd HH:mm:ss} in {area}";
        _lost = _worn ?? [];
        Log(_logger, $"A corpse to pick up (died in {area}).");
    }

    /// <summary>The corpse picked up: their gear checked against what the character wore before dying.</summary>
    public async Task PickedUpAsync(CancellationToken cancellationToken = default)
    {
        if (!Pending)
            return;
        var before = _lost;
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
        _died = null;
        RememberGear();
    }

    private List<string> Gear() =>
        _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped)
            .Select(i => $"{i.Quality} {i.Class}").OrderBy(s => s).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
