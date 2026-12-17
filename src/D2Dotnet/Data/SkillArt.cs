using System.Buffers.Binary;
using System.Collections.Concurrent;
using D2Dotnet.Files;


namespace D2Dotnet.Data;

/// <summary>
/// The icons of skills as the game's skill tree and skill menu show them, from its files: one sheet a class
/// (<c>data/hd/global/ui/spells/sorceress/soskillicon</c>, the small ones; the skills of no class in
/// <c>spells/submenu/skillicon</c>), the skill's picture the one skilldesc.txt's <c>IconCel</c> names. The class's folder
/// and the sheet's two letters are playerclass.txt's name and code of skills.txt's <c>charclass</c>. Each is read once.
/// </summary>
public sealed class SkillArt
{
    private const string Spells = "data/hd/global/ui/spells/";

    private readonly IGameFileProvider _files;
    private readonly Lazy<IReadOnlyDictionary<SkillId, (string Sheet, int Cel)>> _cels;
    private readonly ConcurrentDictionary<string, byte[]?> _sheets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<SkillId, ItemPicture?> _pictures = new();

    /// <summary>The icons in <paramref name="files"/> of <paramref name="data"/>'s skills.</summary>
    public SkillArt(GameDatabase data, IGameFileProvider files)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        _cels = new(() => Cels(data));
    }

    /// <summary>The skill's icon, or null when the game's files have none.</summary>
    public ItemPicture? Of(SkillId skill) =>
        _pictures.GetOrAdd(skill, s => _cels.Value.TryGetValue(s, out var at) ? SpriteSheet.Frame(_sheets.GetOrAdd(at.Sheet, p => _files.ReadFile($"{Spells}{p}.lowend.sprite")), at.Cel) : null);

    // skills.txt's charclass and skilldesc, skilldesc.txt's IconCel, playerclass.txt's names of the codes.
    private static Dictionary<SkillId, (string Sheet, int Cel)> Cels(GameDatabase data)
    {
        var cels = new Dictionary<SkillId, (string, int)>();
        if (data.GetTable("skills") is not { } skills || data.GetTable("skilldesc") is not { } descs)
            return cels;
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (data.GetTable("playerclass") is { } classes && classes.GetColumnIndex("Player Class") is var name and >= 0 && classes.GetColumnIndex("Code") is var code and >= 0)
        {
            for (var row = 0; row < classes.RowCount; row++)
            {
                if (classes.GetString(row, code) is { Length: >= 2 } c)
                    folders.TryAdd(c, $"{classes.GetString(row, name).ToLowerInvariant()}/{c[..2].ToLowerInvariant()}skillicon");
            }
        }

        var (descName, iconCel) = (descs.GetColumnIndex("skilldesc"), descs.GetColumnIndex("IconCel"));
        var icons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; descName >= 0 && iconCel >= 0 && row < descs.RowCount; row++)
        {
            if (!descs.IsEmpty(row, descName) && !descs.IsEmpty(row, iconCel))
                icons.TryAdd(descs.GetString(row, descName), descs.GetInt32(row, iconCel));
        }

        var (id, charClass, desc) = (skills.FindColumn("*Id", "Id"), skills.GetColumnIndex("charclass"), skills.GetColumnIndex("skilldesc"));
        for (var row = 0; id >= 0 && desc >= 0 && row < skills.RowCount; row++)
        {
            if (!skills.TryGetInt64(row, id, out var value) || !icons.TryGetValue(skills.GetString(row, desc), out var cel))
                continue;
            var owner = charClass >= 0 ? skills.GetString(row, charClass) : "";
            var sheet = owner.Length == 0 ? "submenu/skillicon" : folders.GetValueOrDefault(owner);
            if (sheet is not null)
                cels.TryAdd((SkillId)value, (sheet, cel));
        }

        return cels;
    }

}
