namespace D2Dotnet.Automation.Learned;

/// <summary>A <typeparamref name="T"/> for each character on each difficulty they play, while the bot runs.</summary>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
internal sealed class PerCharacter<T>(Func<(string Character, Difficulty Difficulty)?> who)
    where T : class, new()
{
    private readonly Dictionary<(string Character, Difficulty Difficulty), T> _all = [];

    /// <summary>What is kept for who plays now; null while it cannot be told who does.</summary>
    public T? Now => who() is { } now ? Of(now.Character, now.Difficulty) : null;

    /// <summary>What is kept for <paramref name="character"/> on <paramref name="difficulty"/>.</summary>
    public T Of(string character, Difficulty difficulty) =>
        _all.TryGetValue((character, difficulty), out var kept) ? kept : _all[(character, difficulty)] = new T();
}
