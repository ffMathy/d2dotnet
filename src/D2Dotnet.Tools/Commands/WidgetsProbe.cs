using D2Dotnet.Memory;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet probe widgets</c>: the game's top panels, each shown or not, as the reader takes them.</summary>
public sealed class WidgetsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe widgets";

    /// <inheritdoc />
    public override string Usage => ": the game's top panels (the character selection, its creation, the lobby, the game's own), each shown or not";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var reader = game.Reader;
        foreach (var (name, widget) in reader.ReadWidgets().OrderBy(w => w.Key, StringComparer.Ordinal))
            context.Output.WriteLine($"{name}: {(widget.IsShown ? "shown" : "hidden")}");
        context.Output.WriteLine($"In the character selection: {reader.IsInCharacterSelection()}, its creation: {reader.IsInCharacterCreation()}, a game: {reader.IsInGame()}.");
        return 0;
    }
}
