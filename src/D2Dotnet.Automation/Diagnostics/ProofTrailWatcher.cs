namespace D2Dotnet.Automation.Diagnostics;

/// <summary>Whether the run keeps a screenshot trail, and how often it takes a picture.</summary>
public sealed class ProofTrailOptions
{
    /// <summary>Whether the trail is started with the bot; off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Seconds between two regular pictures: 3 unless set.</summary>
    public int Seconds { get; set; } = 3;
}

/// <summary>
/// The screenshot trail (the SampleBot's <c>--trail</c>) as a watcher: started with the bot when
/// <see cref="ProofTrailOptions.Enabled"/> is set, a picture every <see cref="ProofTrailOptions.Seconds"/> and at each key
/// moment (<see cref="ProofTrail"/>); its timer stops with the game's provider.
/// </summary>
// (Stage 69, step 22: was the SampleBot's ProofTrailService.)
public sealed class ProofTrailWatcher(ProofTrail trail, ProofTrailOptions options) : GameWatcher
{
    /// <inheritdoc />
    public override void Start()
    {
        if (options.Enabled)
            trail.Start(seconds: options.Seconds);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            trail.Stop();
        base.Dispose(disposing);
    }
}
