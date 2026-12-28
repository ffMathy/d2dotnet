using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// When something happened to a kind of potion (drunk, run out of), as far back as <paramref name="window"/>, over games too. Written by the
/// bot's flow and the survival watch's thread both.
/// </summary>
internal sealed class PotionLog(TimeSpan window)
{
    private readonly Lock _gate = new();
    private readonly Queue<(PotionType Kind, DateTime At)> _times = new();

    public void Add(PotionType kind, DateTime at)
    {
        lock (_gate)
        {
            _times.Enqueue((kind, at));
            while (at - _times.Peek().At > window)
                _times.Dequeue();
        }
    }

    public int Count(PotionType kind, DateTime now)
    {
        lock (_gate)
            return _times.Count(d => d.Kind == kind && now - d.At <= window);
    }
}
