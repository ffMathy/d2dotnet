using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 22) of the architecture's migration: the SampleBot's hosted service moved here verbatim (its body was
// Bot.Diagnostics.cs's until stage 65); it takes its services from the container and is started by GameWatchers.

/// <summary>
/// Logs where the bot is when no input went out for 5 s with monsters within 12, out of town: the character stood 24 s among
/// Death Maulers in the Bloody Foothills, 55% to dead, no potion drunk and nothing logged (moved from Bot.StartHangProbe).
/// </summary>
public sealed class HangProbe(GameReader reader, IActivityReporter reporter, InputStats inputs, ActivityLog log, MonsterQueries monsters,
    IScreenshots screenshots, IGameClock clock) : GameWatcher
{
    /// <inheritdoc />
    public override void Start()
    {
        var stopping = Stopping;
        var thread = new Thread(() =>
        {
            var (count, since, logged) = (inputs.Count, DateTime.UtcNow, false);
            AreaId? lastArea = null;
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(TimeSpan.FromMilliseconds(500), "StartHangProbe");
                try
                {
                    // (A loading screen or a new area is no hang: it waited 8 s through a portal's load.)
                    var area = reader.ReadMainPlayer()?.Area;
                    if (inputs.Count != count || area != lastArea || reader.ReadMenus().LoadingScreen)
                    {
                        lastArea = area;
                        (count, since, logged) = (inputs.Count, DateTime.UtcNow, false);
                        continue;
                    }
                    if (logged || DateTime.UtcNow - since < TimeSpan.FromSeconds(5) || reader.ReadMainPlayer() is not { } me
                        || me.Area.IsTown() || !monsters.Enemies(me.Position, 12).Any())
                        continue;
                    logged = true;
                    log.Write($"Hang probe: no input for {(DateTime.UtcNow - since).TotalSeconds:F0} s with {monsters.Enemies(me.Position, 12).Count()} monsters within 12 (life {me.LifePercent}%); where: {reporter.Where}; the step: {reporter.Step}.");
                    screenshots.Screenshot("hang probe");
                }
                catch (Exception e) when (e is not AutomationInterruptedException || e is NotInGameException)
                {
                    log.Write($"Hang probe: {e.Message}");
                }
            }
        }) { IsBackground = true, Name = "hang probe" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }
}
