namespace D2Dotnet.Automation.Windows;

/// <summary>A key a person can press, the game's window in front, to tell the bot something: the overlay lists each.</summary>
/// <remarks>
/// The default ones are <see cref="EndKey"/> (stops the bot) and, with <see cref="KeepAwakeServiceCollectionExtensions.AddKeepAwake"/>,
/// <see cref="KeepAwake"/>. One of your own is registered beside them and read by you; no key is ever sent by it.
/// </remarks>
/// <example>
/// <code>
/// sealed class PauseKey : IHotkey
/// {
///     public string Key => "Pause";
///     public string Does => "Pause the bot";
///     public bool? IsOn => false;
/// }
/// services.AddSingleton&lt;IHotkey, PauseKey&gt;();
/// </code>
/// </example>
public interface IHotkey
{
    /// <summary>The key, as it is written on the keyboard.</summary>
    string Key { get; }

    /// <summary>What pressing it does, in a few words.</summary>
    string Does { get; }

    /// <summary>Whether what it switches is on now; null for a key that switches nothing.</summary>
    bool? IsOn { get; }
}
