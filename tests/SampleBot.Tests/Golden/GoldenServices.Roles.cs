using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

internal sealed partial class GoldenServices
{
    // As the GoalHost registers them: the library with the SampleBot's choices.
    private static IServiceCollection AddRoles(IServiceCollection services) => services.AddSampleBot();
}
