using System.Collections.Concurrent;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

// What the item types are kinds of (itemtypes.txt).
public sealed partial class GameDatabase
{
    /// <summary>The chance to block a class has of its own with any shield, in percent: charstats.txt's <c>BlockFactor</c>, added to the shield's; 0 when unknown.</summary>
    /// <param name="characterClass">The class.</param>
    public int BlockFactorOf(CharacterClass characterClass)
    {
        if (GetTable("charstats") is not { } table || !table.HasColumn("BlockFactor"))
            return 0;
        var row = Enumerable.Range(0, table.RowCount).FirstOrDefault(r => string.Equals(table.GetString(r, 0), characterClass.ToString(), StringComparison.OrdinalIgnoreCase), -1);
        return row < 0 ? 0 : table.GetInt32(row, "BlockFactor");
    }

    /// <summary>
    /// True when item type <paramref name="type"/> is <paramref name="ancestor"/> or one of its kinds: the
    /// <c>Equiv1</c> and <c>Equiv2</c> columns of itemtypes.txt, followed up (a staff is a weapon, a circlet a helm and
    /// armor). Codes compare exactly; an unknown type is no kind of anything but itself.
    /// </summary>
    public bool IsItemType(string type, string ancestor)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(ancestor);
        return _kindsOf.GetOrAdd(type, KindsOf).Contains(ancestor);
    }

    // Each type with all it is a kind of, followed up once: weighing gear asks tens of thousands of times.
    private readonly ConcurrentDictionary<string, HashSet<string>> _kindsOf = new(StringComparer.Ordinal);

    private HashSet<string> KindsOf(string type)
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([type]);
        while (pending.TryPop(out var code))
        {
            if (!kinds.Add(code) || code.Length == 0 || ItemTypes.Find(code) is not { } info)
                continue;
            pending.Push(info.Equiv1);
            pending.Push(info.Equiv2);
        }

        return kinds;
    }

    /// <summary>
    /// The class that alone can use an item type: its own <see cref="ItemTypeInfo.Class"/> or one of the types it is
    /// a kind of (a Wolf Head is a pelt, a druid item); empty when any class can.
    /// </summary>
    public string ClassOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([type]);
        while (pending.TryPop(out var code))
        {
            if (code.Length == 0 || !seen.Add(code) || ItemTypes.Find(code) is not { } info)
                continue;
            if (info.Class.Length > 0)
                return info.Class;
            pending.Push(info.Equiv1);
            pending.Push(info.Equiv2);
        }

        return "";
    }
}
