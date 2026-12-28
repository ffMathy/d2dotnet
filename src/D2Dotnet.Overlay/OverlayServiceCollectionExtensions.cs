using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Windows;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Memory;
using D2Dotnet.Overlay.Contributors;
using D2Dotnet.Overlay.Minimap;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Overlay;

/// <summary>Registers the overlay (.claude/rules/projects-and-layers.md: <c>.AddOverlay()</c>).</summary>
public static class OverlayServiceCollectionExtensions
{
    /// <summary>
    /// Adds the overlay and its seven contributors on the game's container: what it needs is the game's
    /// (<see cref="GameReader"/>, <see cref="GameWindow"/>, <see cref="GameDatabase"/>) and the automation's
    /// (<see cref="IActivityReporter"/>, <see cref="IAutomationEvents"/>); the minimap's paths come from the
    /// <see cref="IRouteSource"/> registered, else from the automation's walk and teleports (<see cref="WalkRouteSource"/>)
    /// where those are registered. What was registered first (an <see cref="EventFeed"/> made
    /// early, to keep the lines logged before the game) is kept. Start it with <see cref="OverlayHost.Start"/>.
    /// </summary>
    public static IServiceCollection AddOverlay(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<OverlayImageStore>();
        // (Stage 69, step 3: the overlay's last frame is what the screenshots lay over the game's picture.)
        services.TryAddSingleton<IScreenshotLayer>(sp => sp.GetRequiredService<OverlayImageStore>());
        services.TryAddSingleton<IOverlayProjection>(sp => new GameWindowProjection(sp.GetRequiredService<GameWindow>()));
        services.TryAddSingleton(sp => new EventFeed(sp.GetRequiredService<IAutomationEvents>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(sp => new CharacterPanel(sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<IAutomationEvents>(),
            sp.GetService<GameDatabase>(), sp.GetService<GameReader>() is { } reader ? () => reader.ReadMapContext()?.Difficulty : null));
        services.TryAddSingleton(sp => new Possessions(sp.GetRequiredService<GameDatabase>(), Art(sp), [sp.GetRequiredService<Wishes>(), .. sp.GetServices<IItemNotes>()]));
        services.TryAddSingleton(sp => new Wishes(sp.GetService<IWishList>(), sp.GetRequiredService<GameDatabase>(), Art(sp)));
        services.TryAddSingleton(sp => new WorldMarkers(sp.GetRequiredService<IOverlayProjection>()));
        services.TryAddSingleton(sp => new TargetLines(sp.GetRequiredService<IAutomationEvents>(), sp.GetRequiredService<IOverlayProjection>(),
            sp.GetService<GameInstall>() is { } install ? new SkillArt(install.Data, install.Files) : null, sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(sp => new ActQuests(sp.GetRequiredService<GameDatabase>()));
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<CharacterPanel>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<WorldMarkers>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<Possessions>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<Wishes>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<TargetLines>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<ActQuests>());
        services.AddSingleton<IOverlayContributor>(sp => sp.GetRequiredService<EventFeed>());
        // The overlay's own game state: read afresh at each frame (its own generation), never the bot's cache.
        services.TryAddSingleton(sp => new OverlayHost(sp.GetServices<IOverlayContributor>(),
            new CachedGameState(sp.GetRequiredService<GameReader>(), new GameStateGeneration()),
            sp.GetRequiredService<OverlayImageStore>(), sp.GetRequiredService<TimeProvider>()) { Art = sp.GetService<GameInstall>() is { } install ? new InterfaceArt(install.Files) : null, Minimap = Map(sp) });
        return services;
    }

    // The minimap reads the game on its own thread, so it has a state of its own too.
    private static MinimapComposer Map(IServiceProvider sp)
    {
        var reader = sp.GetRequiredService<GameReader>();
        var acts = sp.GetService<IActMap>();
        return new MinimapComposer(new CachedGameState(reader, new GameStateGeneration()), () => acts?.KnownAct, () => reader.ReadMapContext()?.Seed,
            Routes(sp), sp.GetService<GameDatabase>()?.Localization, sp.GetRequiredService<TimeProvider>());
    }

    private static ItemArt? Art(IServiceProvider sp) => sp.GetService<GameInstall>() is { } install ? new ItemArt(install.Data, install.Files) : null;

    // The minimap's paths: the host's source, else the automation's movement's; null without either.
    private static IRouteSource? Routes(IServiceProvider sp) => sp.GetService<IRouteSource>()
        ?? (sp.GetService<Walker>() is { } walker
            ? new WalkRouteSource(walker, sp.GetRequiredService<WalkMobility>(), sp.GetRequiredService<TeleportPlanner>())
            : null);
}
