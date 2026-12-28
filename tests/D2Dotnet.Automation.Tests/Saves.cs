using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests;

/// <summary>Characters' saves as the game holds them in its memory, for the fakes that answer that read.</summary>
internal static class Saves
{
    /// <summary>The save of <paramref name="name"/>: nothing done yet in any difficulty.</summary>
    public static CharacterSave Of(string name, SavedMercenary? mercenary = null) =>
        new(name, [.. Enumerable.Repeat(new SavedProgress(new Dictionary<QuestId, QuestStatus>(), [], StatReset.None), 3)], mercenary);

    /// <summary>The save with the progress <paramref name="on"/> a difficulty changed.</summary>
    public static CharacterSave With(this CharacterSave save, Difficulty on, Func<SavedProgress, SavedProgress> change) =>
        save with { Progress = [.. save.Progress.Select((progress, at) => at == (int)on ? change(progress) : progress)] };

    /// <summary>The save with the rewards of <paramref name="quests"/>, and no others, waiting in <paramref name="on"/>.</summary>
    public static CharacterSave Waiting(this CharacterSave save, Difficulty on, params QuestId[] quests) =>
        save.With(on, progress => progress with { Quests = quests.ToDictionary(q => q, _ => QuestStatus.RewardPending) });
}
