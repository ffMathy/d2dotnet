using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace D2Dotnet.Tools.Commands;

/// <summary>
/// <c>d2dotnet run portal-timing [--times 3] [--settle 4] [--area ColdPlains]</c>: opens a town portal, takes it, comes back by it, over
/// and over, with each way of clicking on it in turn, and writes how long each part took.
/// </summary>
public sealed class PortalTimingCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run portal-timing";

    /// <inheritdoc />
    public override string Usage => "[--times 3] [--settle 4] [--area ColdPlains]: town portals opened and taken, each way of clicking on them as many times; the times of each part";

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(arguments);
        var (agent, output) = (session.Agent, session.Output);
        var portals = session.Services.GetRequiredService<TownPortalService>();
        var bus = session.Services.GetRequiredService<IMessageBus>();
        var reporter = session.Services.GetRequiredService<D2Dotnet.Automation.Diagnostics.IActivityReporter>();
        var times = int.TryParse(arguments.Option("times"), out var asked) ? asked : 3;
        var settle = int.TryParse(arguments.Option("settle"), out var seconds) ? seconds : 4;
        var area = Enum.Parse<AreaId>(arguments.Option("area") ?? nameof(AreaId.ColdPlains), ignoreCase: true);
        var ways = Enum.GetValues<PortalClicking>();
        var taken = ways.ToDictionary(w => w, _ => new List<PortalTimes>());
        var failed = ways.ToDictionary(w => w, _ => 0);
        try
        {
            // (The ways in turn, not one after the other: the computer's load changes meanwhile.)
            for (var i = 0; i < times * ways.Length; i++)
            {
                if (agent.State.Player.Area != area)
                    await agent.Travel.ToAsync(area, cancellationToken).ConfigureAwait(false);
                // (Just come by one, the game takes them through no other for some seconds, which are not the click's: 2.5 s and
                // more from the sight of the next when it was cast 1 to 2 s after, 1 s when 20 s after. Its state JustPortaled stays
                // on them for minutes and says nothing of it.)
                var round = $"Timing the town portal, {i + 1} of {times * ways.Length}";
                reporter.Step = round;
                await session.Clock.DelayAsync(TimeSpan.FromSeconds(settle), "PortalTiming", cancellationToken).ConfigureAwait(false);
                portals.Clicking = ways[i % ways.Length];
                if (await bus.InvokeAsync<bool>(new TakePortalHome(round), cancellationToken).ConfigureAwait(false) && portals.Last is { Cast: not null, Leaving: not null } last)
                    taken[portals.Clicking].Add(last);
                else
                    failed[portals.Clicking]++;
                if (session.Reader.ReadInventory().Items.Where(b => b.Class == ItemId.TomeOfTownPortal).Sum(b => b.GetStat(StatId.Quantity) ?? 0) < 2)
                    await agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken).ConfigureAwait(false);
                if (!await bus.InvokeAsync<bool>(new TakePortalBack(area), cancellationToken).ConfigureAwait(false))
                    output.WriteLine("Not back by the portal: by the waypoint.");
            }
        }
        finally
        {
            portals.Clicking = PortalClicking.Repeated;
            foreach (var way in ways)
            {
                var all = taken[way];
                output.WriteLine($"{way}: {all.Count} portals taken, {failed[way]} not, {Spread(all.Select(t => (double)t.Clicks))} clicks; ms (least, median, worst):");
                output.WriteLine($"  the cast to the portal seen {Spread(all.Select(t => (t.Seen - t.Cast)?.TotalMilliseconds))}");
                output.WriteLine($"  seen to risen {Spread(all.Select(t => (t.Open - t.Seen)?.TotalMilliseconds))}");
                output.WriteLine($"  seen to leaving {Spread(all.Select(t => (t.Leaving - t.Seen)?.TotalMilliseconds))}");
                output.WriteLine($"  the cast to leaving {Spread(all.Select(t => (t.Leaving - t.Cast)?.TotalMilliseconds))}");
            }
        }

        return 0;
    }

    private static string Spread(IEnumerable<double?> values) => Spread(values.OfType<double>());

    private static string Spread(IEnumerable<double> values) =>
        values.Order().ToList() is { Count: > 0 } sorted ? $"{sorted[0]:F0}, {sorted[sorted.Count / 2]:F0}, {sorted[^1]:F0}" : "none";
}
