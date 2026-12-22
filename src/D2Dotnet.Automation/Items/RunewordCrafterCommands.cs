using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

/// <summary>Every runeword their runes make in the bases the character has made, worn when an upgrade: true when one was made.</summary>
public sealed record MakeRunewords : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "making runewords";
}

/// <summary>One runeword made: true when it was.</summary>
/// <param name="Plan">The runeword, its base and whom it is for.</param>
public sealed record MakeRuneword(RunewordPlan Plan) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => $"making {Plan.Runeword.Name}";
}

/// <summary>A runeword's base given its sockets in the Horadric Cube: true when it was.</summary>
/// <param name="Plan">The runeword whose base wants its sockets.</param>
public sealed record SocketInCube(RunewordPlan Plan) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => $"socketing the base for {Plan.Runeword.Name} in the cube";
}

/// <summary>The commands run by <see cref="RunewordCrafter"/>.</summary>
public static class RunewordCrafterHandler
{
    /// <summary>Makes them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(MakeRunewords command, RunewordCrafter service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.MakeAllAsync(cancellationToken);
    }

    /// <summary>Makes it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(MakeRuneword command, RunewordCrafter service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.MakeAsync(command.Plan, cancellationToken);
    }

    /// <summary>Sockets it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(SocketInCube command, RunewordCrafter service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SocketInCubeAsync(command.Plan, cancellationToken);
    }
}
