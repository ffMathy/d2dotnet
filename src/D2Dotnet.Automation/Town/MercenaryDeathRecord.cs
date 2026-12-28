using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// When the mercenary was last brought back and when they died after it, for each character and difficulty, while the bot runs. A life of a few
/// minutes is no bargain at what the next one costs (<see cref="MercenaryService.WorthBringingBack"/>).
/// </summary>
public sealed class MercenaryDeathRecord
{
    private readonly Dictionary<(string Character, Difficulty Difficulty), (DateTime Back, DateTime? Died)> _lives = [];

    /// <summary>When they were last brought back and when they died after it; null when not known.</summary>
    public (DateTime Back, DateTime? Died)? LastLife(string character, Difficulty difficulty) => _lives.TryGetValue((character, difficulty), out var life) ? life : null;

    /// <summary>They were brought back at <paramref name="at"/>.</summary>
    public void BroughtBack(string character, Difficulty difficulty, DateTime at) => _lives[(character, difficulty)] = (at, null);

    /// <summary>They died at <paramref name="at"/>: noted once for each time they were brought back.</summary>
    public void Died(string character, Difficulty difficulty, DateTime at)
    {
        if (LastLife(character, difficulty) is { Died: null } life && at > life.Back)
            _lives[(character, difficulty)] = (life.Back, at);
    }
}
