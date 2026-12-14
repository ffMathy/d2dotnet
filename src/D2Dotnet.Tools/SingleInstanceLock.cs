namespace D2Dotnet.Tools;

/// <summary>The lock that keeps two senders of input to the game apart (the SampleBot, a command that sends input).</summary>
public interface ISingleInstanceLock
{
    /// <summary>Takes the lock; null when another holder has it. Disposing what is returned lets it go.</summary>
    IDisposable? TryAcquire();
}

/// <summary>
/// The SampleBot's single-instance mutex (<c>Local\D2Dotnet.SampleBot</c>): a command that sends input and the bot
/// exclude each other, as two bots did ("two bots at once would fight over the cursor and the keys").
/// </summary>
public sealed class MutexSingleInstanceLock(string name = MutexSingleInstanceLock.SampleBotName) : ISingleInstanceLock
{
    /// <summary>The SampleBot's mutex's name, the default.</summary>
    public const string SampleBotName = @"Local\D2Dotnet.SampleBot";

    /// <summary>The mutex's name.</summary>
    public string Name { get; } = name;

    /// <inheritdoc />
    public IDisposable? TryAcquire()
    {
        var mutex = new Mutex(true, Name, out var first);
        if (first)
            return mutex;
        mutex.Dispose();
        return null;
    }
}
