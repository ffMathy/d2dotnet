using D2Dotnet.Automation.Windows;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

#region Contributor
internal sealed class ChestMarker(IOverlayProjection projection) : IOverlayContributor
{
    public void Contribute(OverlayContext context)
    {
        if (context.Player is not { } player)
            return;
        var chests = context.State.Objects.Where(o => o.IsChest && o.Position.DistanceTo(player.Position) <= 30)
            .Select(o => projection.ToClient(player.Position, o.Position));
        context.Scene.Enemies = [.. context.Scene.Enemies, .. chests];
        context.Scene.Step += $" ({player.TotalGold:N0} gold)";
    }
}
#endregion

internal static class Overlays
{
    public static IServiceCollection AddMyOverlay(this IServiceCollection services)
    {
        #region Register
        services.AddOverlay();
        services.AddSingleton<IOverlayContributor, ChestMarker>();
        #endregion
        return services;
    }

    public static void Show(IServiceProvider bot)
    {
        #region Start
        bot.GetRequiredService<OverlayHost>().Start(bot.GetRequiredService<GameWindow>().Handle);
        #endregion
    }
}
