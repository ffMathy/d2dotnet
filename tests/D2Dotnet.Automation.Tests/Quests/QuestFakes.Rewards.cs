namespace D2Dotnet.Automation.Tests.Quests;

// What the rewards' tests ask of the quests' bot besides (the main file is at its length).
internal sealed partial class FakeQuestBot
{
    /// <summary>The clicks that put her own weapon back do nothing.</summary>
    public bool WeaponClicksFail { get; set; }

    Task<bool> Automation.Interaction.IObjectUse.StrikeObjectAsync(ObjectId objectClass, Func<bool> done, int maxStrikes, CancellationToken cancellationToken)
    {
        Calls.Add($"StrikeObject {objectClass}");
        for (var strike = 0; strike < maxStrikes && !done(); strike++)
            OnUse?.Invoke(objectClass);
        return Task.FromResult(done());
    }
}
