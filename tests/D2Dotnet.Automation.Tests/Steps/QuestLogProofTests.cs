using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>The quest log pictured: opened in town alone, open in its picture, and shut after it.</summary>
public sealed class QuestLogProofTests
{
    private const int QuestLogKey = 0x51;

    private readonly FakeGame _game = new()
    {
        Player = FakeGame.Alive(AreaId.PandemoniumFortress),
        Keys = new KeyBindings { QuestLog = new KeyBinding(new Key(QuestLogKey, 0), default) },
    };

    private readonly KeptInput _input = new();
    private readonly FakeClock _clock = new();

    // The menus as each picture was taken.
    private readonly List<OpenMenus> _pictured = [];

    public QuestLogProofTests() => _input.OnKey = key => _game.Menus = key switch
    {
        // (The key goes to an NPC's open menu, not to the game.)
        QuestLogKey when !_game.Menus.NpcInteract => new OpenMenus { QuestLog = true },
        VirtualKeys.Escape => default,
        _ => _game.Menus,
    };

    [Fact]
    public async Task In_town_the_log_is_open_in_its_picture_and_shut_after_it()
    {
        await Proof().TakeAsync("Hephasto dead");
        Assert.True(Assert.Single(_pictured).QuestLog);
        Assert.Equal(default, _game.Menus);
    }

    // (Every picture after a talk showed Alkor's menu and no quest log: run3867 18:54:06, 22 December 2026.)
    [Fact]
    public async Task The_menu_a_speech_ends_in_does_not_keep_the_log_out_of_its_picture()
    {
        // The speech ends just as the key is pressed: its menu takes the key.
        var answer = _input.OnKey!;
        var spoke = false;
        _input.OnKey = key =>
        {
            if (key == QuestLogKey && !spoke)
            {
                spoke = true;
                _game.Menus = new OpenMenus { NpcInteract = true };
                return;
            }

            answer(key);
        };
        await Proof().TakeAsync("the reward taken");
        Assert.True(Assert.Single(_pictured) is { QuestLog: true, NpcInteract: false });
    }

    // (Opened beside Endugu's Soul Killers, half the window covered: run3865 18:35:55, 22 December 2026.)
    [Fact]
    public async Task Out_of_town_the_game_alone_is_pictured_and_no_key_pressed()
    {
        _game.Player = FakeGame.Alive(AreaId.RiverOfFlame);
        await Proof().TakeAsync("Hephasto dead");
        Assert.False(Assert.Single(_pictured).QuestLog);
        Assert.Empty(_input.Keys);
    }

    private QuestLogProof Proof()
    {
        var events = new AutomationEventBus();
        var shots = new Pictures(this);
        return new QuestLogProof(new PanelCloser(_game.Reader, _input, _clock), _input, new KeyBindingsCache(_game.Reader), _clock, shots,
            new ProofTrail(shots, events, new AreaArrivalGuard(events)));
    }

    private sealed class Pictures(QuestLogProofTests test) : IScreenshots
    {
        public string Folder => "";

        public string? Screenshot(string reason)
        {
            test._pictured.Add(test._game.Menus);
            return reason;
        }

        public string? Save(string folder, string prefix, string reason, bool log) => Screenshot(reason);

        public void KeepWithinBudget()
        {
        }

        public void Flush()
        {
        }
    }
}
