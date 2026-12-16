using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// A chore that neither fights nor flees (a pick-up, a chest, a shrine) runs under a peril scope: the heartbeat's survival
// check looks at it every beat, and the scope's token is cancelled the moment her life falls fast or the chore's own
// threat comes near, so the chore breaks off and the fight (or the flight) takes over. (2026-12-16: picking up gold and
// opening chests, she let monsters take her dangerously low: the pick-up only looked at the monsters before each item, not
// while it walked to it and waited for the click.)

/// <summary>When a chore that neither fights nor flees is broken off (an options record).</summary>
public sealed record PerilOptions
{
    /// <summary>How far back her life is looked at for a fall.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The share of her life lost within <see cref="Window"/> that breaks a chore off: a tenth in a second, what two or three
    /// blows of a Hell pack take (the survival policy flees only at far more; a chore is broken off long before).
    /// </summary>
    public double Fall { get; init; } = 0.1;
}

/// <summary>The chores running now that a peril breaks off, looked at by the heartbeat's survival check.</summary>
public sealed class PerilWatch
{
    private readonly VitalsHistory _vitals;
    private readonly PerilOptions _options;
    private readonly List<PerilScope> _scopes = [];

    /// <summary>A watch on <paramref name="vitals"/>, by <paramref name="options"/>.</summary>
    /// <param name="vitals">Her life of the last seconds, as the survival check sees it.</param>
    /// <param name="options">How fast a fall breaks a chore off.</param>
    public PerilWatch(VitalsHistory vitals, PerilOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(vitals);
        (_vitals, _options) = (vitals, options ?? new PerilOptions());
    }

    /// <summary>
    /// A chore begins: its scope's token is cancelled with <paramref name="outer"/>, or when her life falls fast, or when
    /// <paramref name="threat"/> says a danger is near (asked at each beat). Dispose it when the chore is over.
    /// </summary>
    /// <param name="chore">The chore, for the log ("picking up the Gold").</param>
    /// <param name="threat">True while monsters that are a danger stand near her (null: her life alone).</param>
    /// <param name="outer">The chore's own token.</param>
    public PerilScope Begin(string chore, Func<bool>? threat, CancellationToken outer)
    {
        var scope = new PerilScope(this, chore, threat, outer);
        lock (_scopes)
            _scopes.Add(scope);
        return scope;
    }

    internal void End(PerilScope scope)
    {
        lock (_scopes)
            _scopes.Remove(scope);
    }

    /// <summary>At a beat: every chore running is broken off when her life fell fast, or its threat is near.</summary>
    /// <param name="player">Her, as the beat read her.</param>
    /// <param name="now">The beat's time.</param>
    public void Beat(MainPlayer player, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(player);
        PerilScope[] running;
        lock (_scopes)
            running = [.. _scopes];
        if (running.Length == 0)
            return;
        var fall = FallOf(player, now);
        foreach (var scope in running)
        {
            if (fall is { } why)
                scope.Trip(why);
            else if (scope.Threat?.Invoke() == true)
                scope.Trip("monsters that are a danger came near");
        }
    }

    // Her life lost within the window, when that is the share that breaks a chore off.
    private string? FallOf(MainPlayer player, DateTime now)
    {
        var max = player.GetStat(StatId.MaxLife) ?? 0;
        var life = player.GetStat(StatId.Life) ?? 0;
        if (max <= 0)
            return null;
        var highest = _vitals.HighestWithin(now, _options.Window, life);
        var lost = highest - life;
        return lost >= max * _options.Fall ? $"her life fell by {lost} ({100.0 * lost / max:F0}%) in {_options.Window.TotalSeconds:0.#} s" : null;
    }
}

/// <summary>A chore watched for peril: its <see cref="Token"/> is cancelled when one comes.</summary>
public sealed class PerilScope : IDisposable
{
    private readonly PerilWatch _watch;
    private readonly CancellationTokenSource _cancel;

    internal PerilScope(PerilWatch watch, string chore, Func<bool>? threat, CancellationToken outer)
    {
        (_watch, Chore, Threat) = (watch, chore, threat);
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(outer);
    }

    /// <summary>The chore, for the log.</summary>
    public string Chore { get; }

    internal Func<bool>? Threat { get; }

    /// <summary>Cancelled with the chore's own token, or when a peril came.</summary>
    public CancellationToken Token => _cancel.Token;

    /// <summary>Why the chore was broken off; null while it was not.</summary>
    public string? Tripped { get; private set; }

    internal void Trip(string why)
    {
        if (Tripped is not null)
            return;
        Tripped = why;
        _cancel.Cancel();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _watch.End(this);
        _cancel.Dispose();
    }
}
