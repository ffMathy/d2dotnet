using D2Dotnet;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The reads of a <see cref="GameReader"/> answered from a recorded <see cref="Moment"/> (stage 3 of
/// docs/architecture.md): what the bot would have read then. <see cref="Menus"/>, <see cref="Quests"/> and
/// <see cref="Player"/> can be put in its place, for a test that asks what the decision would be with them so.
/// </summary>
internal sealed class ReplaySource(Moment moment) : IGameReadSource
{
    /// <summary>The moment answered from.</summary>
    public Moment Moment { get; set; } = moment;

    /// <summary>The open panels in place of the moment's, or null.</summary>
    public OpenMenus? Menus { get; set; }

    /// <summary>The quest statuses in place of the moment's, or null.</summary>
    public IReadOnlyDictionary<QuestId, QuestStatus>? Quests { get; set; }

    /// <summary>The main player in place of the moment's, or null.</summary>
    public MainPlayer? Player { get; set; }

    /// <summary>The inventory in place of the moment's, or null.</summary>
    public Inventory? Inventory { get; set; }

    /// <summary>Where she is (seed, difficulty, area) in place of the moment's, or null.</summary>
    public MapContext? Map { get; set; }

    /// <summary>The players (her corpse among them) in place of the moment's, or null.</summary>
    public IReadOnlyList<PlayerUnit>? Players { get; set; }

    /// <summary>The monsters in place of the moment's, or null.</summary>
    public IReadOnlyList<Monster>? Monsters { get; set; }

    /// <summary>How many times each part was read.</summary>
    public Dictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

    public T Read<T>(string read)
    {
        Reads[read] = Reads.GetValueOrDefault(read) + 1;
        var s = Moment.Snapshot;
        object? value = read switch
        {
            "Snapshot" => s with
            {
                Player = Player ?? s.Player, Menus = Menus ?? s.Menus, Quests = Quests ?? s.Quests, Inventory = Inventory ?? s.Inventory,
                Monsters = Monsters ?? s.Monsters, Map = Map ?? s.Map,
            },
            "MainPlayer" => Player ?? s.Player,
            "Players" => Players ?? s.Players,
            "Monsters" => Monsters ?? s.Monsters,
            "Corpses" => s.Corpses,
            "Objects" => s.Objects,
            "Inventory" => Inventory ?? s.Inventory,
            "Party" => s.Party,
            "Hover" => s.Hover,
            "Menus" => Menus ?? s.Menus,
            "Widgets" => s.Widgets,
            "Quests" => Quests ?? s.Quests,
            "KeyBindings" => s.KeyBindings,
            "Map" => Map ?? s.Map,
            "Missiles" => Moment.Missiles,
            "Warps" => Moment.Warps,
            "RoomCollisions" => Moment.RoomCollisions,
            "LevelRooms" => Moment.LevelRooms,
            "IsInGame" or "PlayerInWorld" => (Player ?? s.Player) is not null,
            "IsOnline" => s.IsOnline,
            "LegacyGraphics" => s.LegacyGraphics,
            "TerrorZones" => s.TerrorZones,
            "OnlineGame" => s.Game,
            _ => throw new InvalidOperationException($"A read of {read}, which the recorded moments do not hold."),
        };
        return (T)value!;
    }
}

/// <summary>The input a golden test's roles (<see cref="GoldenServices"/>) send: kept in order, sent nowhere; a test can act on each.</summary>
internal sealed class RecordingGameInput : IGameInput
{
    private (int X, int Y) _aim;

    /// <summary>The inputs sent, as a recording holds them.</summary>
    public List<RecordedInput> Sent { get; } = [];

    /// <summary>Called after each input is kept (a test's stand-in for the game's answer to it).</summary>
    public Action<RecordedInput>? OnSent { get; set; }

    private void Send(RecordedInput input)
    {
        Sent.Add(input);
        OnSent?.Invoke(input);
    }

    public void AimAt((int X, int Y) screen) => _aim = screen;

    public void LeftClick() => Send(new RecordedInput(nameof(LeftClick), _aim));

    public void RightClick() => Send(new RecordedInput(nameof(RightClick), _aim));

    public void ShiftLeftClick() => Send(new RecordedInput(nameof(ShiftLeftClick), _aim));

    public void RightClickStandingStill() => Send(new RecordedInput(nameof(RightClickStandingStill), _aim));

    public void PressKey(int virtualKey) => Send(new RecordedInput(nameof(PressKey), _aim, virtualKey));

    public void ShiftPressKey(int virtualKey) => Send(new RecordedInput(nameof(ShiftPressKey), _aim, virtualKey));

    public void TypeText(string text) => Send(new RecordedInput(nameof(TypeText), Text: text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        Send(new RecordedInput(nameof(Peek), screen));
        return read();
    }
}
