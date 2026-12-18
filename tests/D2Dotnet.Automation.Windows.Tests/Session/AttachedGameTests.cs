using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Data;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>
/// The attached game (stage 69 of the architecture's migration, step 22; was the SampleBot's GoalHost.Run.cs): one program of a
/// name at a time, and what is registered of a game attached for a look only.
/// </summary>
public sealed class AttachedGameTests
{
    [Fact]
    public void A_second_program_of_the_name_does_not_attach()
    {
        var name = $"Tests.{Guid.NewGuid():N}";
        using var other = new Mutex(true, $@"Local\D2Dotnet.{name}", out var first);
        Assert.True(first);
        using var log = new RunLog(TextWriter.Null);

        // (Refused before anything of a game is looked for: none is started, none attached.)
        Assert.Null(GameAttachment.Attach(new() { InstanceName = name }, new GameDatabase(new NoFiles()), new DataFolder(DataFolder.DefaultPath()),
            log.Activity, NullLoggerFactory.Instance));
    }

    [Fact]
    public async Task Without_a_hook_the_input_refuses_and_is_written_down_when_recorded()
    {
        var path = Path.Combine(Path.GetTempPath(), $"attached-{Guid.NewGuid():N}.jsonl");
        try
        {
            var game = new FakeGame();
            using (var recorder = new SnapshotRecorder(path))
            {
                var attached = new GameAttachment(new GameProcess(new NoProcess()), game.Reader, recorder: recorder);
                Assert.True(attached.IsReadOnly);
                var services = new ServiceCollection().AddD2Automation().AddCharacterProfiles().AddAttachedGame(attached).AddGameEntrance()
                    .AddSingleton(GameWindow.FromHandle(0, new D2Dotnet.Automation.World.GameClock(TimeProvider.System)));
                await using var provider = services.BuildServiceProvider();

                Assert.IsType<RecordedGameInput>(provider.GetRequiredService<IGameInput>());
                Assert.IsType<ScreenSearchTargeter>(provider.GetRequiredService<IUnitTargeter>());
                Assert.True(provider.GetRequiredService<IGameEntryWindows>().IsReadOnly);
                Assert.ThrowsAny<Exception>(() => provider.GetRequiredService<IGameInput>().LeftClick());
            }

            Assert.Equal("LeftClick", Assert.Single(SnapshotRecording.Read(path).OfType<RecordedSend>()).Input.Input);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoProcess : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => false;

        public void Dispose()
        {
        }
    }
}
