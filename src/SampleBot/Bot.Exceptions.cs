using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

/// <summary>The bot stopped on purpose, with the reason.</summary>
internal class BotStopped(string reason) : Exception(reason);

/// <summary>Life is low and nothing is left to drink: the bot retreats to town (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class LowLife(string reason) : Exception(reason);

/// <summary>An errand in town (selling, repairs): the bot goes by town portal and comes back (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class NeedTown(string reason) : Exception(reason);

/// <summary>Something too dangerous for the character is near: the bot leaves the area (see <see cref="Bot.IsDeadly"/>).</summary>
internal sealed class TooDangerous(string reason) : Exception(reason);

/// <summary>The bot could not get past something on the way (see <see cref="Bot.WalkTo"/>).</summary>
internal sealed class Stuck(string reason) : BotStopped(reason);

/// <summary>The character died, here (see <see cref="Bot.Respawn"/>).</summary>
internal sealed class Died(AreaId area, Point position) : Exception($"Died in {area} at {position}.")
{
    public AreaId Area => area;

    public Point Position => position;
}
