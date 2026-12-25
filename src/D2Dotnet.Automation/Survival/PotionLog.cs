using System.Globalization;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// When something happened to a kind of potion (drunk, run out of), as far back as <paramref name="window"/>: kept over games, and over
/// restarts in <paramref name="file"/> (null: in memory only). Written by the bot's flow and the survival watch's thread both.
/// </summary>
internal sealed class PotionLog(TimeSpan window, string? file)
{
    private readonly Lock _gate = new();
    private readonly Queue<(PotionType Kind, DateTime At)> _times = new();
    private bool _loaded;

    public void Add(PotionType kind, DateTime at)
    {
        lock (_gate)
        {
            Load();
            _times.Enqueue((kind, at));
            while (_times.Count > 0 && at - _times.Peek().At > window)
                _times.Dequeue();
            if (file is null)
                return;
            try
            {
                DataFolder.WriteAllLines(file, _times.Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.Kind} {d.At.Ticks}")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // only a memory across restarts
            }
        }
    }

    public int Count(PotionType kind, DateTime now)
    {
        lock (_gate)
        {
            Load();
            return _times.Count(d => d.Kind == kind && now - d.At <= window);
        }
    }

    private void Load()
    {
        if (_loaded)
            return;
        _loaded = true;
        if (file is null || !File.Exists(file))
            return;
        try
        {
            foreach (var line in DataFolder.ReadAllLines(file))
            {
                if (line.Split(' ') is [var kind, var at] && Enum.TryParse<PotionType>(kind, out var potion)
                    && long.TryParse(at, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks))
                    _times.Enqueue((potion, new DateTime(ticks, DateTimeKind.Utc)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // none kept
        }
    }
}
