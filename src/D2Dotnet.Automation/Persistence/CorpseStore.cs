namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The corpse waiting to be picked up and the gear the character wore, kept on disk so a run stopped or killed while the corpse
/// lies anywhere is caught by the next one. One for the whole bot, whatever the character (as before; per character
/// is a behaviour change of its own, .claude/rules/state-lifetimes.md).
/// </summary>
/// <remarks>
/// Default <see cref="CorpseFileStore"/>, text files in the <see cref="DataFolder"/>. Register one of your own
/// before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="ICorpseStore"/></example>
public interface ICorpseStore
{
    /// <summary>True while a corpse is marked as waiting to be picked up.</summary>
    bool Pending { get; }

    /// <summary>The marker's lines: the first says when and where the character died, the rest the gear the character wore. Throws when there is no marker.</summary>
    IReadOnlyList<string> PendingLines();

    /// <summary>Marks a corpse as waiting, with <paramref name="text"/> (when and where, a line, then the gear).</summary>
    void MarkPending(string text);

    /// <summary>The corpse is picked up or lost: the marker goes.</summary>
    void ClearPending();

    /// <summary>The gear last remembered (one item a line); empty when none was.</summary>
    string RememberedGear();

    /// <summary>Remembers <paramref name="gear"/> (one item a line).</summary>
    void RememberGear(string gear);
}

/// <summary>
/// <see cref="ICorpseStore"/> in <c>corpse-pending.txt</c> and <c>gear.txt</c>, as the SampleBot's CorpseGuard kept
/// them. Errors are not hidden: losing the marker would lose the gear.
/// </summary>
public sealed class CorpseFileStore(DataFolder folder) : ICorpseStore
{
    private string PendingFile => folder.PathOf("corpse-pending.txt");

    private string GearFile => folder.PathOf("gear.txt");

    /// <inheritdoc/>
    public bool Pending => File.Exists(PendingFile);

    /// <inheritdoc/>
    public IReadOnlyList<string> PendingLines() => File.ReadAllLines(PendingFile);

    /// <inheritdoc/>
    public void MarkPending(string text) => DataFolder.WriteAllText(PendingFile, text);

    /// <inheritdoc/>
    public void ClearPending() => File.Delete(PendingFile);

    /// <inheritdoc/>
    public string RememberedGear() => File.Exists(GearFile) ? File.ReadAllText(GearFile) : "";

    /// <inheritdoc/>
    public void RememberGear(string gear) => DataFolder.WriteAllText(GearFile, gear);
}
