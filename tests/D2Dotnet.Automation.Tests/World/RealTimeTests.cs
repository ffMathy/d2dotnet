namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The tests that wait on the machine's own time (timers, pool threads): run alone, after the others. Beside the golden
/// tests and the simulations, a build server's few cores left a timer or a pool thread waiting longer than the test did.
/// </summary>
[CollectionDefinition(nameof(RealTimeTests), DisableParallelization = true)]
public sealed class RealTimeTests;
