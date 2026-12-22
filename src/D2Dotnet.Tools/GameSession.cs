using D2Dotnet.Automation;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Tools;

/// <summary>
/// What a command that plays the game works with (stage 67 of the architecture's migration): the <see cref="GameAgent"/> of the
/// game the character is in (L4: travel, the NPCs, fights, the town, the quests), the reader, the clock every wait goes through,
/// their level's walkable grid, the gear's judgements, the screenshot, and the game's services (the input, the window,
/// the process). It is made from the game's provider (<see cref="From"/>; until stage 69's step 21 round the
/// SampleBot's bot).
/// </summary>
public sealed class GameSession
{
    private readonly Func<MapGrid> _gridHere;
    private readonly Func<string, string?> _screenshot;

    /// <summary>A session over <paramref name="agent"/> and the game's services.</summary>
    /// <param name="agent">The agent of the game the character is in.</param>
    /// <param name="reader">The reader of the game's memory.</param>
    /// <param name="clock">The clock every wait goes through.</param>
    /// <param name="gear">What the bot thinks of items.</param>
    /// <param name="gridHere">The walkable grid of their level, the game's collision of the loaded rooms laid over it.</param>
    /// <param name="screenshot">Saves a screenshot for a moment; its path, or null when none was taken.</param>
    /// <param name="output">Where the command's findings go.</param>
    /// <param name="services">The game's services (the input, the window, the process, the bot's own).</param>
    public GameSession(GameAgent agent, GameReader reader, IGameClock clock, GearEvaluator gear, Func<MapGrid> gridHere,
        Func<string, string?> screenshot, TextWriter output, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(gridHere);
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(services);
        (Agent, Reader, Clock, Gear, Output, Services) = (agent, reader, clock, gear, output, services);
        (_gridHere, _screenshot) = (gridHere, screenshot);
    }

    /// <summary>A session over the roles of <paramref name="services"/> (the library's, as <c>AddD2Automation</c> registers them).</summary>
    /// <param name="services">The game's provider.</param>
    /// <param name="output">Where the command's findings go.</param>
    public static GameSession From(IServiceProvider services, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(services);
        var (grid, screenshots) = (services.GetRequiredService<IPlayerGrid>(), services.GetRequiredService<IScreenshots>());
        return new GameSession(services.GetRequiredService<GameAgent>(), services.GetRequiredService<GameReader>(), services.GetRequiredService<IGameClock>(),
            services.GetRequiredService<GearEvaluator>(), grid.GridHere, moment => screenshots.Screenshot(moment), output, services);
    }

    /// <summary>The agent of the game the character is in.</summary>
    public GameAgent Agent { get; }

    /// <summary>The reader of the game's memory.</summary>
    public GameReader Reader { get; }

    /// <summary>The clock every wait goes through.</summary>
    public IGameClock Clock { get; }

    /// <summary>What the bot thinks of items.</summary>
    public GearEvaluator Gear { get; }

    /// <summary>Where the command's findings go.</summary>
    public TextWriter Output { get; }

    /// <summary>The game's services.</summary>
    public IServiceProvider Services { get; }

    /// <summary>The walkable grid of their level, the game's collision of the loaded rooms laid over it.</summary>
    public MapGrid GridHere() => _gridHere();

    /// <summary>A screenshot for <paramref name="moment"/>; its path, or null when none was taken.</summary>
    public string? Screenshot(string moment) => _screenshot(moment);
}
