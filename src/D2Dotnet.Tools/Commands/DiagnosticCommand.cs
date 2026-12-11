namespace D2Dotnet.Tools.Commands;

/// <summary>
/// A read-only diagnostic (sends no input): its name, its usage, and its body over the context and arguments. The
/// positional arguments it needs are checked first; when one is missing, its usage is shown (exit 1).
/// </summary>
public abstract class DiagnosticCommand : IDiagnosticCommand
{
    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract string Usage { get; }

    /// <inheritdoc />
    public virtual bool SendsInput => false;

    /// <summary>How many positional arguments the command needs.</summary>
    protected virtual int RequiredArguments => 0;

    /// <inheritdoc />
    public Task<int> RunAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Positional.Count < RequiredArguments)
        {
            context.Error.WriteLine($"Usage: d2dotnet {Name} {Usage}");
            return Task.FromResult(1);
        }

        return RunCoreAsync(context, arguments, cancellationToken);
    }

    /// <summary>The command's body.</summary>
    protected abstract Task<int> RunCoreAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken);
}

/// <summary>
/// A read-only look at the running game: attached without a hook, nothing sent, so it runs beside a playing bot. It
/// runs only in an offline game, as the SampleBot's probes did.
/// </summary>
public abstract class LiveProbeCommand : DiagnosticCommand
{
    /// <inheritdoc />
    protected sealed override Task<int> RunCoreAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        var game = context.Live;
        return !game.CheckInGame(context.Output) ? Task.FromResult(1) : Task.FromResult(Probe(context, game, arguments));
    }

    /// <summary>The probe's body, over the attached game.</summary>
    protected abstract int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments);
}

/// <summary>A look at the game's install alone (its files, tables and generated maps): the game need not run.</summary>
public abstract class OfflineCommand : DiagnosticCommand
{
    /// <inheritdoc />
    protected sealed override Task<int> RunCoreAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken) =>
        Task.FromResult(Run(context, arguments));

    /// <summary>The command's body.</summary>
    protected abstract int Run(DiagnosticContext context, DiagnosticArguments arguments);

    /// <summary>The seed of <c>--seed</c> (hex), else 0x3CF40E7A (the probes' D2_SEED and its default).</summary>
    protected static uint Seed(DiagnosticArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return Convert.ToUInt32(arguments.Option("seed") ?? "3CF40E7A", 16);
    }
}
