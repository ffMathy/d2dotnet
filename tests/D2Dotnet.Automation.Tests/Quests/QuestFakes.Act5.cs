using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

// What Act 5's quests ask of the fake besides, and the confirmation's Enter (out of QuestFakes.cs, over 800 lines).
internal sealed partial class FakeQuestBot
{
    // ---- Act 5 (stage 58) ----

    /// <summary>Where each level places objects of each class (the cages).</summary>
    public Dictionary<(AreaId Area, ObjectId Class), List<Point>> Placements { get; } = [];

    /// <summary>What a fight that passes some over does (the waves killed).</summary>
    public Action<int>? OnFightWorth { get; set; }

    /// <summary>What the last such fight takes for worth it.</summary>
    public Func<Monster, bool>? Worth { get; private set; }

    /// <summary>The inputs sent so far.</summary>
    public InputStats Inputs { get; } = new();

    public bool InGame { get; set; } = true;

    public bool AtCharacterSelection { get; set; }

    public Difficulty On { get; set; } = Difficulty.Normal;

    /// <summary>What starting a game on a difficulty does (true: started).</summary>
    public Func<Difficulty, bool>? OnStart { get; set; }

    public IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass) => Placements.GetValueOrDefault((area, objectClass), []);

    public void FightNearby(int range, Func<Monster, bool> worth)
    {
        Calls.Add($"FightNearbyWorth {range}");
        Worth = worth;
        OnFightWorth?.Invoke(range);
    }

    public Point? NearestWalkable(AreaId here, Point target, int within) => target;

    public Task SkipEndAsync(TimeSpan limit, CancellationToken cancellationToken = default)
    {
        SkipEndCinematic(limit);
        return Task.CompletedTask;
    }

    public void SkipEndCinematic(TimeSpan limit) => Calls.Add($"SkipEndCinematic {limit.TotalMinutes}");

    public Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Task.FromResult(StartFromCharacterSelection(difficulty));

    public bool StartFromCharacterSelection(Difficulty difficulty)
    {
        Calls.Add($"StartFromCharacterSelection {difficulty}");
        return BeginGame(difficulty);
    }

    public Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Task.FromResult(NewGameOn(difficulty));

    public bool NewGameOn(Difficulty difficulty)
    {
        Calls.Add($"NewGameOn {difficulty}");
        return BeginGame(difficulty);
    }

    private bool BeginGame(Difficulty difficulty)
    {
        if (!(OnStart?.Invoke(difficulty) ?? true))
            return false;
        On = difficulty;
        return true;
    }

    // ---- IGameInput (the confirmation's Enter) ----

    void IGameInput.AimAt((int X, int Y) screen) => throw NoClicks();

    void IGameInput.LeftClick() => throw NoClicks();

    void IGameInput.RightClick() => throw NoClicks();

    void IGameInput.ShiftLeftClick() => throw NoClicks();

    void IGameInput.RightClickStandingStill() => throw NoClicks();

    void IGameInput.ShiftPressKey(int virtualKey) => throw NoClicks();

    void IGameInput.TypeText(string text) => throw NoClicks();

    T IGameInput.Peek<T>((int X, int Y) screen, Func<T> read) => throw NoClicks();
}
