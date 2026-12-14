using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

internal sealed partial class GoldenServices
{
    // The library as it registers itself, every clock wait a safe point (as a bot plays with it).
    private static IServiceCollection AddRoles(IServiceCollection services) => services
        .AddSingleton(new ClockOptions { BeatOnWait = true })
        // (A recorded moment is one moment: by the real clock, a slow run would see its monsters standing still and choose a Meteor.)
        .AddSingleton(new MonsterMotionTracker(new OneMoment()))
        .AddD2Automation()
        .AddCharacterProfiles();

    private sealed class OneMoment : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    }
}
