using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Their corpse lying in town picked up, their gear with it.</summary>
public sealed record PickUpCorpseInTown : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "picking up their corpse";
}

/// <summary>The commands run by <see cref="TownVisitEnds"/>.</summary>
public static class TownVisitEndsHandler
{
    /// <summary>Picks it up.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    /// <returns>True when nothing of theirs lies there any more.</returns>
    public static Task<bool> Handle(PickUpCorpseInTown command, TownVisitEnds service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.PickUpCorpseInTownAsync(cancellationToken);
    }
}
