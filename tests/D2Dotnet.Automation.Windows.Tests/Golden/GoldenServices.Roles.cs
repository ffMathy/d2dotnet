using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

internal sealed partial class GoldenServices
{
    // The library as it registers itself, every clock wait a safe point (as a bot plays with it).
    private static IServiceCollection AddRoles(IServiceCollection services) => services
        .AddSingleton(new ClockOptions { BeatOnWait = true })
        .AddD2Automation()
        .AddCharacterProfiles();
}
