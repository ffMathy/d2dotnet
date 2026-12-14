namespace D2Dotnet;

/// <summary>The warning every bot, package and page of this library gives, in one wording: never online.</summary>
public static class OfflineOnly
{
    /// <summary>What a bot says first on its console, before it touches the game (DocsTests holds the pages to the same words).</summary>
    public const string Notice =
        "Do not use this online. On Battle.net it will most likely get your account banned at once. "
        + "Use it only offline, in single player, where no other player can be hurt or cheated.";
}
