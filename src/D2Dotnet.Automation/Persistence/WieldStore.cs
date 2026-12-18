using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Persistence;

// Stage 53 of the architecture's migration (.claude/rules/state-lifetimes.md): the weapon a quest weapon replaced (the SampleBot's static
// Act3.OldWeapon) is also kept on disk, so a restart mid-quest (the bot stopped and started again in the same game, whose
// unit ids still hold) still puts the old weapon back.

/// <summary>The weapon taken off for a quest weapon, remembered per character until it is worn again.</summary>
/// <remarks>
/// Default <see cref="WieldFileStore"/>, a file per character in the <see cref="DataFolder"/>. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IWieldStore"/></example>
public interface IWieldStore
{
    /// <summary>The unit id of the weapon <paramref name="character"/> took off, or null when none is remembered.</summary>
    UnitId? OldWeapon(string character);

    /// <summary>Remembers <paramref name="weapon"/> as the one <paramref name="character"/> took off.</summary>
    void RememberOldWeapon(string character, UnitId weapon);

    /// <summary>The old weapon is worn again (or given up): forgotten.</summary>
    void ForgetOldWeapon(string character);
}

/// <summary>
/// <see cref="IWieldStore"/> in <c>old-weapon-&lt;character&gt;.txt</c>: the unit id, in decimal. A unit id holds only
/// within the game it was read in; the equipment service checks the weapon is still carried before wearing it.
/// </summary>
public sealed class WieldFileStore(DataFolder folder) : IWieldStore
{
    private string FileOf(string character) => folder.PathOf(StoreKey.ForCharacter("old-weapon", character), ".txt");

    /// <inheritdoc/>
    public UnitId? OldWeapon(string character)
    {
        var file = FileOf(character);
        return File.Exists(file) && uint.TryParse(File.ReadAllText(file).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? new UnitId(id)
            : null;
    }

    /// <inheritdoc/>
    public void RememberOldWeapon(string character, UnitId weapon) =>
        DataFolder.WriteAllText(FileOf(character), weapon.Value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public void ForgetOldWeapon(string character) => File.Delete(FileOf(character));
}

/// <summary>An <see cref="IWieldStore"/> kept in memory for the run (no file): for tests and runs without a data folder.</summary>
public sealed class InMemoryWieldStore : IWieldStore
{
    private readonly Dictionary<string, UnitId> _old = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public UnitId? OldWeapon(string character) => _old.TryGetValue(character, out var id) ? id : null;

    /// <inheritdoc/>
    public void RememberOldWeapon(string character, UnitId weapon) => _old[character] = weapon;

    /// <inheritdoc/>
    public void ForgetOldWeapon(string character) => _old.Remove(character);
}
