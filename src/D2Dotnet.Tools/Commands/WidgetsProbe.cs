using D2Dotnet.Memory;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet probe widgets</c>: the game's top panels, each shown or not, as the reader takes them.</summary>
public sealed class WidgetsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe widgets";

    /// <inheritdoc />
    public override string Usage => "[--seconds n]: the game's top panels (the character selection, its creation, the lobby, the game's own), each shown or not; with seconds, each change of them and of the panel flags";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var reader = game.Reader;
        if (arguments.Option("seconds") is { } seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(int.Parse(seconds));
            var before = "";
            while (DateTime.UtcNow < until)
            {
                var shown = string.Join(" ", reader.ReadWidgets().Where(w => w.Value.IsShown).Select(w => w.Key).Order(StringComparer.Ordinal))
                            + $" | flags {string.Join(" ", reader.ReadPanelFlagsSet().Select(f => $"{f:X2}"))}";
                if (shown != before)
                    context.Output.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {shown}");
                before = shown;
                Thread.Sleep(15);
            }

            return 0;
        }

        foreach (var (name, widget) in reader.ReadWidgets().OrderBy(w => w.Key, StringComparer.Ordinal))
            context.Output.WriteLine($"{name}: {(widget.IsShown ? "shown" : "hidden")}");
        context.Output.WriteLine($"In the character selection: {reader.IsInCharacterSelection()}, its creation: {reader.IsInCharacterCreation()}, a game: {reader.IsInGame()}.");
        return 0;
    }
}
