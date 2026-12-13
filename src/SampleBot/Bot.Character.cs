using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Extensions.DependencyInjection;

// Stage 40 of docs/architecture.md: the profile she plays with, and the game scope. Stage 69 (step 2): they are the DI
// extensions' CurrentGame (moved verbatim with its comments, and the GameScopeOnEntry handler with it); hand-built here,
// as it reads her through the bot's heartbeat. These forward to it while the quests and town files call them.
internal sealed partial class Bot
{
    /// <summary>The profile of each class (the built-in ones without a container).</summary>
    public ICharacterProfileProvider ProfileProvider => profiles ?? CharacterProfileProvider.Default;

    /// <summary>The game she is in: its scope (opened after each entry) and the profile she plays with.</summary>
    public CurrentGame Game => field ??= new CurrentGame(gameScopes, reader, ProfileProvider, Player, new BotLogger<CurrentGame>());

    /// <summary>The scope of the game she is in, or null before one is opened (or without a container).</summary>
    public GameScope? GameScope => Game.GameScope;

    /// <summary>The profile she plays with: the game scope's, else her class's.</summary>
    public CharacterProfile Profile => Game.Profile;

    /// <summary>
    /// Opens the scope of the game she is in (the old one disposed) and logs who she plays as. Nothing without a
    /// container, or out of a game.
    /// </summary>
    public void OpenGameScope() => Game.OpenGameScope();

    /// <summary>
    /// Her points spent by the plan of her profile, clicked through <paramref name="ui"/>, the caller's own (stage 69, step
    /// 17: the library's PointSpender, was the SampleBot's CharacterBuild). Hand-built: it takes the gear evaluator and the
    /// panels' clicks.
    /// </summary>
    public PointSpender PointsOn(GameUi ui) => new(reader, PlayerRead, ActMap, data, Items, BotStores.QuestProgress, () => Profile, ui);
}
