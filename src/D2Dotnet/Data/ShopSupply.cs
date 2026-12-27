using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// The plain (not magic) weapons and armour each vendor can have, from weapons.txt and armor.txt: the <c>CharsiMax</c>,
/// <c>FaraMax</c>... columns, each kind replaced by its <c>NightmareUpgrade</c> or <c>HellUpgrade</c> in the higher
/// difficulties (a Falchion is sold as a Broad Sword in Nightmare, a Voulge as a Halberd; <c>xxx</c>: not replaced). What the
/// columns mean: https://locbones.github.io/D2R_DataGuide/.
/// </summary>
public sealed class ShopSupply
{
    // The vendors as the columns name them.
    private static readonly FrozenDictionary<string, MonsterId> Columns = new Dictionary<string, MonsterId>(StringComparer.Ordinal)
    {
        ["Charsi"] = MonsterId.Charsi, ["Gheed"] = MonsterId.Gheed, ["Akara"] = MonsterId.Akara, ["Fara"] = MonsterId.Fara,
        ["Lysander"] = MonsterId.Lysander, ["Drognan"] = MonsterId.Drognan, ["Elzix"] = MonsterId.Elzix, ["Hratli"] = MonsterId.Hratli,
        ["Alkor"] = MonsterId.Alkor, ["Ormus"] = MonsterId.Ormus, ["Asheara"] = MonsterId.Asheara, ["Halbu"] = MonsterId.Halbu,
        ["Jamella"] = MonsterId.Jamella, ["Larzuk"] = MonsterId.Larzuk, ["Malah"] = MonsterId.Malah, ["Anya"] = MonsterId.Drehya,
    }.ToFrozenDictionary();

    private readonly Dictionary<(MonsterId Vendor, Difficulty Difficulty), List<(ItemInfo Kind, bool Always)>> _sold = [];
    private readonly HashSet<(MonsterId Vendor, ItemId Kind)> _alwaysOther = [];

    /// <summary>Reads what is sold from <paramref name="data"/>'s tables (nothing where they have no vendor columns).</summary>
    public ShopSupply(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        foreach (var file in new[] { "weapons", "armor" })
        {
            var t = data.GetRequiredTable(file);
            var code = t.GetRequiredColumnIndex("code");
            int nightmare = t.GetColumnIndex("NightmareUpgrade"), hell = t.GetColumnIndex("HellUpgrade");
            var vendors = Columns.Select(c => (Vendor: c.Value, Min: t.GetColumnIndex(c.Key + "Min"), Max: t.GetColumnIndex(c.Key + "Max"))).Where(v => v.Max >= 0).ToList();
            for (var row = 0; row < t.RowCount; row++)
            {
                if (data.FindItem(t.GetString(row, code)) is not { } kind)
                    continue;
                foreach (var (vendor, min, max) in vendors.Where(v => t.TryGetInt64(row, v.Max, out var most) && most > 0))
                {
                    var always = min >= 0 && t.TryGetInt64(row, min, out var least) && least > 0;
                    Add(vendor, Difficulty.Normal, kind, always);
                    Add(vendor, Difficulty.Nightmare, Replaced(row, nightmare, kind), always);
                    Add(vendor, Difficulty.Hell, Replaced(row, hell, kind), always);
                }
            }

            ItemInfo Replaced(int row, int column, ItemInfo kind) => column >= 0 && data.FindItem(t.GetString(row, column)) is { } other ? other : kind;
        }

        if (data.GetTable("misc") is { } misc && misc.FindColumn("code") is >= 0 and var name)
        {
            foreach (var (column, vendor) in Columns)
            {
                if (misc.FindColumn(column + "Min") is not (>= 0 and var min))
                    continue;
                for (var row = 0; row < misc.RowCount; row++)
                {
                    if (misc.TryGetInt64(row, min, out var least) && least > 0 && data.FindItem(misc.GetString(row, name)) is { } kind)
                        _alwaysOther.Add((vendor, kind.Id));
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="vendor"/> has <paramref name="kind"/>, a potion, a scroll, a key (misc.txt), in every game: Thawing Potions
    /// with Akara, Lysander, Jamella and Malah, and never with Ormus.
    /// </summary>
    public bool AlwaysHas(MonsterId vendor, ItemId kind) => _alwaysOther.Contains((vendor, kind));

    /// <summary>The plain kinds <paramref name="vendor"/> can have in the difficulty.</summary>
    public IReadOnlyList<ItemInfo> SoldBy(MonsterId vendor, Difficulty difficulty) =>
        _sold.TryGetValue((vendor, difficulty), out var sold) ? sold.Select(s => s.Kind).ToList() : [];

    /// <summary>Whether <paramref name="vendor"/> has a plain <paramref name="kind"/> in every game of the difficulty.</summary>
    public bool AlwaysSells(MonsterId vendor, Difficulty difficulty, ItemId kind) =>
        _sold.TryGetValue((vendor, difficulty), out var sold) && sold.Exists(s => s.Kind.Id == kind && s.Always);

    private void Add(MonsterId vendor, Difficulty difficulty, ItemInfo kind, bool always)
    {
        if (!_sold.TryGetValue((vendor, difficulty), out var sold))
            _sold[(vendor, difficulty)] = sold = [];
        var index = sold.FindIndex(s => s.Kind.Id == kind.Id);
        if (index < 0)
            sold.Add((kind, always));
        else if (always)
            sold[index] = (kind, true);
    }
}
