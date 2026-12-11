using D2Dotnet.Overlay;

/// <summary>
/// The paths the overlay draws (stage 68 of docs/architecture.md: what GoalHost.Run.cs's Overlay.Route and
/// Overlay.Teleports read of the bot): the walk's (<see cref="Bot.Route"/>, <see cref="Bot.RouteAt"/>,
/// <see cref="Bot.WalkingTo"/>) and the teleports' (<see cref="Bot.TeleportRoute"/>, <see cref="Bot.TeleportRouteAt"/>).
/// It goes with <c>Bot</c> at stage 69, for one over the library's WalkMobility, Walker and TeleportPlanner.
/// </summary>
internal sealed class BotRouteSource(Bot bot) : IRouteSource
{
    public RouteSnapshot Read() => new(bot.Route, bot.RouteAt, bot.WalkingTo, bot.TeleportRoute, bot.TeleportRouteAt);
}
