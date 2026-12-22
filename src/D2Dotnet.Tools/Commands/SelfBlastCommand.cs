using D2Dotnet.Automation;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Tools.Commands;

/// <summary>
/// <c>d2dotnet run self-blast [--times 3] [--area ColdPlains] [--skill Meteor]</c>: with no monster near, the spell at their
/// own feet and on their mercenary's spot, and the least life of both while it falls and burns.
/// </summary>
public sealed class SelfBlastCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run self-blast";

    /// <inheritdoc />
    public override string Usage => "[--times 3] [--area ColdPlains] [--skill Meteor]: the spell at their own feet and on their mercenary, no monster near: whether it hurts them";

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(arguments);
        var (agent, reader, output) = (session.Agent, session.Reader, session.Output);
        var blast = session.Services.GetRequiredService<CrowdBlast>();
        var reporter = session.Services.GetRequiredService<D2Dotnet.Automation.Diagnostics.IActivityReporter>();
        var times = int.TryParse(arguments.Option("times"), out var asked) ? asked : 3;
        var area = Enum.Parse<AreaId>(arguments.Option("area") ?? nameof(AreaId.ColdPlains), ignoreCase: true);
        var skill = Enum.Parse<SkillId>(arguments.Option("skill") ?? nameof(SkillId.Meteor), ignoreCase: true);
        if (agent.State.Player.Area != area)
            await agent.Travel.ToAsync(area, cancellationToken).ConfigureAwait(false);
        Monster? Mercenary() => reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        for (var i = 0; i < times * 2; i++)
        {
            reporter.Step = $"Trying whether their own {skill} hurts them or their mercenary, {i + 1} of {times * 2}";
            var (me, mercenary) = (agent.State.Player, Mercenary());
            if (reader.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(me.Position) <= 20))
            {
                output.WriteLine("Monsters near: what they do to them would be counted too. Not cast.");
                return 1;
            }

            var onThem = i % 2 == 1 && mercenary is not null;
            var at = onThem ? mercenary!.Position : me.Position;
            var (character, them) = (me.GetStat(StatId.Life) ?? 0, mercenary?.GetStat(StatId.Life) ?? 0);
            if (!await blast.CastAsync(me, skill, at, onThem ? "on their mercenary, to see whether it hurts" : "at their own feet, to see whether it hurts", cancellationToken).ConfigureAwait(false))
                continue;
            var (least, leastTheir, nearest, nearestTheir) = (character, them, double.MaxValue, double.MaxValue);
            var since = session.Clock.Time.GetTimestamp();
            var shot = false;
            while (session.Clock.Time.GetElapsedTime(since) is var passed && passed < TimeSpan.FromSeconds(5))
            {
                await session.Clock.DelayAsync(TimeSpan.FromMilliseconds(30), "SelfBlast", cancellationToken).ConfigureAwait(false);
                if (reader.ReadMainPlayer() is { } now)
                    (least, nearest) = (Math.Min(least, now.GetStat(StatId.Life) ?? least), Math.Min(nearest, now.Position.DistanceTo(at)));
                if (Mercenary() is { } merc)
                    (leastTheir, nearestTheir) = (Math.Min(leastTheir, merc.GetStat(StatId.Life) ?? leastTheir), Math.Min(nearestTheir, merc.Position.DistanceTo(at)));
                if (!shot && passed > TimeSpan.FromSeconds(1.4))
                    shot = session.Screenshot($"self-blast-{(onThem ? "mercenary" : "themselves")}") is not null;
            }

            output.WriteLine($"{skill} {(onThem ? "on their mercenary" : "at their own feet")}: their life {character}, least {least} ({nearest:F0} from it); "
                + $"theirs {them}, least {leastTheir} ({(nearestTheir < double.MaxValue ? $"{nearestTheir:F0} from it" : "none")}).");
        }

        return 0;
    }
}
