namespace D2Dotnet.Automation.Tests.Quests;

// What the rewards' tests ask of the quests' bot besides (the main file is at its length).
internal sealed partial class FakeQuestBot
{
    /// <summary>The clicks that put her own weapon back do nothing.</summary>
    public bool WeaponClicksFail { get; set; }
}
