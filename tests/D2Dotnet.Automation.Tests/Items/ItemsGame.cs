using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>A game of settable parts: the player and the inventory; no monsters.</summary>
internal sealed class ItemsGame : IGameReadSource
{
    public MainPlayer? Player { get; set; }

    public CharacterSave? Save { get; set; }

    public Inventory Inventory { get; set; } = new();

    public List<Monster> Monsters { get; set; } = [];

    public Dictionary<QuestId, QuestStatus> Quests { get; } = [];

    public GameReader Reader { get; }

    public ItemsGame() =>
        Reader = new GameReader(new GameProcess(new NoMemory()), GoldenGame.Install!.Data, default(GameOffsets)) { Source = this };

    public T Read<T>(string read) => (T)(read switch
    {
        "Save" => Save,
        "MainPlayer" => Player,
        "Inventory" => Inventory,
        "Quests" => Quests,
            "Monsters" => (object)Monsters,
        "IsInGame" or "PlayerInWorld" => Player is not null,
        _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
    })!;

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
