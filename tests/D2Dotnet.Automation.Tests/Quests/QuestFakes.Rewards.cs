using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

// What the rewards' tests ask of the quests' bot besides (the main file is at its length).
internal sealed partial class FakeQuestBot
{
    /// <summary>The clicks that put her own weapon back do nothing.</summary>
    public bool WeaponClicksFail { get; set; }

    /// <summary>What comes once a quest's weapon is in her hand.</summary>
    public Action? OnWield { get; set; }

    /// <summary>The item Charsi's imbue is for; null: any plain one.</summary>
    public Automation.Items.IImbueBases? ImbueBases { get; set; }

    /// <summary>The commands' bus: the room made for a reward; null: none is.</summary>
    public Wolverine.IMessageBus? Bus { get; set; }

    /// <summary>Where what the quests remember is kept; null: nowhere.</summary>
    public Automation.Persistence.DataFolder? Folder { get; set; }

    private UnitId? Wielded(UnitId? old)
    {
        OnWield?.Invoke();
        return old;
    }

    Task<bool> Automation.Interaction.IObjectUse.StrikeObjectAsync(ObjectId objectClass, Func<bool> done, int maxStrikes, CancellationToken cancellationToken)
    {
        Calls.Add($"StrikeObject {objectClass}");
        for (var strike = 0; strike < maxStrikes && !done(); strike++)
            OnUse?.Invoke(objectClass);
        return Task.FromResult(done());
    }
}
