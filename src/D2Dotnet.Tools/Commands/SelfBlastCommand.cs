using D2Dotnet.Automation;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Tools.Commands;

/// <summary>
/// <c>d2dotnet run self-blast [--times 3] [--area ColdPlains] [--skill Meteor]</c>: with no monster near, the spell at her
/// own feet and on her mercenary's spot, and the least life of both while it falls and burns.
/// </summary>
public sealed class SelfBlastCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run self-blast";

    /// <inheritdoc />
    public override string Usage => "[--times 3] [--area ColdPlains] [--skill Meteor]: the spell at her own feet and on her mercenary, no monster near: whether it hurts them";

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
            reporter.Step = $"Trying whether her own {skill} hurts her or her mercenary, {i + 1} of {times * 2}";
            var (me, mercenary) = (agent.State.Player, Mercenary());
            if (reader.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(me.Position) <= 20))
            {
                output.WriteLine("Monsters near: what they do to her would be counted too. Not cast.");
                return 1;
            }

            var onHim = i % 2 == 1 && mercenary is not null;
            var at = onHim ? mercenary!.Position : me.Position;
            var (hers, his) = (me.GetStat(StatId.Life) ?? 0, mercenary?.GetStat(StatId.Life) ?? 0);
            if (!await blast.CastAsync(me, skill, at, onHim ? "on her mercenary, to see whether it hurts" : "at her own feet, to see whether it hurts", cancellationToken).ConfigureAwait(false))
                continue;
            var (least, leastHis, nearest, nearestHis) = (hers, his, double.MaxValue, double.MaxValue);
            var since = session.Clock.Time.GetTimestamp();
            var shot = false;
            while (session.Clock.Time.GetElapsedTime(since) is var passed && passed < TimeSpan.FromSeconds(5))
            {
                await session.Clock.DelayAsync(TimeSpan.FromMilliseconds(30), "SelfBlast", cancellationToken).ConfigureAwait(false);
                if (reader.ReadMainPlayer() is { } now)
                    (least, nearest) = (Math.Min(least, now.GetStat(StatId.Life) ?? least), Math.Min(nearest, now.Position.DistanceTo(at)));
                if (Mercenary() is { } him)
                    (leastHis, nearestHis) = (Math.Min(leastHis, him.GetStat(StatId.Life) ?? leastHis), Math.Min(nearestHis, him.Position.DistanceTo(at)));
                if (!shot && passed > TimeSpan.FromSeconds(1.4))
                    shot = session.Screenshot($"self-blast-{(onHim ? "mercenary" : "herself")}") is not null;
            }

            output.WriteLine($"{skill} {(onHim ? "on her mercenary" : "at her own feet")}: her life {hers}, least {least} ({nearest:F0} from it); "
                + $"his {his}, least {leastHis} ({(nearestHis < double.MaxValue ? $"{nearestHis:F0} from it" : "none")}).");
        }

        return 0;
    }
}
