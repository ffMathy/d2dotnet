// Memory layout from d2go pkg/memory/game_reader.go (github.com/hectorgimenez/d2go, MIT, (c) 2023 Héctor Giménez).

using System.Collections.Frozen;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

/// <summary>
/// Reads the state of a running game: a whole <see cref="GameSnapshot"/>, or one part of it. The constructor scans the
/// game code for the <see cref="GameOffsets"/>; the fixed addresses and structure offsets are those of the D2R build
/// d2go targets (see <c>docs/memory.md</c>).
/// </summary>
/// <remarks>
/// The reader keeps no state besides its offsets, so it is safe to use from several threads. Each read sees the game as
/// it is at that moment; a snapshot's parts are read one after the other while the game runs.
/// </remarks>
public sealed partial class GameReader
{
    // Relative to the module base. Reign of the Warlock moved d2go's game_reader.go addresses; the quests and the selected
    // character name were found again in a running game (see docs/memory.md). The others are d2go's, unchecked.
    internal const nuint QuestsAddress = 0x1EDAF78; // d2go 0x22E2978
    internal const nuint SelectedCharacterNameAddress = 0x1E15848; // d2go 0x2A01A50
    internal const nuint CharacterSelectionNameAddress = 0x1D67395; // found 2026-12-07: "Testing, a zero, ace" over "McDruidFace"
    internal const nuint LegacyGraphicsAddress = 0x21E2308;
    internal const nuint IsOnlineAddress = 0x2140ED0;
    internal const nuint LastGameAddress = 0x29DBD10;
    internal const nuint FpsAddress = 0x2140DF4;

    // Where the panel flags start, before the UI offset.
    internal const nuint UIFlagsBefore = 0x14;

    // The game keeps one hash table of 128 unit lists per unit type, 1024 bytes apart.
    internal const int UnitTableBuckets = 128;
    internal const int UnitTableSize = UnitTableBuckets * 8;

    // Guards against reading garbage forever: the longest unit, skill or party list, and the most stats, followed.
    internal const int MaxListLength = 0x4000;
    internal const int MaxStats = 0x1000;

    /// <summary>A reader of <paramref name="process"/>; scans the game code for the offsets.</summary>
    /// <param name="process">The game process; the reader does not dispose it.</param>
    /// <param name="database">The game data, for item types and object classes.</param>
    /// <exception cref="InvalidOperationException">The game module could not be read.</exception>
    /// <exception cref="InvalidDataException">A code pattern is not in the game module (an unsupported game build).</exception>
    public GameReader(GameProcess process, GameDatabase database)
        : this(process, database, GameOffsets.Find((process ?? throw new ArgumentNullException(nameof(process))).ReadModule()))
    {
    }

    /// <summary>
    /// A reader of <paramref name="process"/> with offsets found before, for example by an earlier scan of the same game
    /// build. The running game keeps some of its code unreadable, and which pages changes while it runs, so a scan can
    /// miss a pattern that an earlier one found: keeping the offsets of a build avoids that.
    /// </summary>
    /// <param name="process">The game process; the reader does not dispose it.</param>
    /// <param name="database">The game data, for item types and object classes.</param>
    /// <param name="offsets">The offsets of the running game build.</param>
    public GameReader(GameProcess process, GameDatabase database, GameOffsets offsets)
    {
        Process = process ?? throw new ArgumentNullException(nameof(process));
        Database = database ?? throw new ArgumentNullException(nameof(database));
        // (Only when the game's monstats is there: a reader over test data has none, and every monster is killable then.)
        _unkillable = new(() => Database.GetTable("monstats") is null ? [] : Database.Monsters.Where(m => !m.Killable).Select(m => m.Id).ToFrozenSet());
        _bosses = new(() => Database.GetTable("monstats") is null ? [] : Database.Monsters.Where(m => m.IsBoss).Select(m => m.Id).ToFrozenSet());
        Offsets = offsets;
    }

    /// <summary>
    /// What sees each part of the game state read through the public reads (a recorder), or null. Set it before the
    /// reads to observe; it is called on the reading thread (see <see cref="IGameReadObserver"/>).
    /// </summary>
    public IGameReadObserver? Observer { get; set; }

    /// <summary>
    /// Where the public reads come from instead of the process, or null (the game's memory): a recording replayed, for
    /// tests of code that reads through a reader (see <see cref="IGameReadSource"/>).
    /// </summary>
    public IGameReadSource? Source { get; set; }

    // Hands a part read to the observer, if any, and returns it.
    private T Observed<T>(string read, T value)
    {
        Observer?.Observed(read, value);
        return value;
    }

    /// <summary>The game process.</summary>
    public GameProcess Process { get; }

    /// <summary>The game data the reader looks item types and object classes up in.</summary>
    public GameDatabase Database { get; }

    // The monster classes the game never lets die (monstats' killable).
    private readonly Lazy<FrozenSet<MonsterId>> _unkillable;

    // monstats.txt's bosses.
    private readonly Lazy<FrozenSet<MonsterId>> _bosses;

    /// <summary>The offsets found in the game code.</summary>
    public GameOffsets Offsets { get; }

    private nuint Module(nuint offset) => unchecked(Process.ModuleBaseAddress + offset);

    /// <summary>Reads the whole game state.</summary>
    public GameSnapshot ReadSnapshot()
    {
        if (Source is { } source)
            return source.Read<GameSnapshot>("Snapshot");
        var hover = ReadHover();
        var players = ReadPlayers(hover);
        var mainUnit = players.FirstOrDefault(p => p.IsMainPlayer);
        var player = mainUnit is null ? null : ReadMainPlayer(mainUnit);
        var map = mainUnit is null ? null : ReadMapContext(mainUnit);
        var origin = player?.Position ?? default;
        var (monsters, corpses) = ReadMonsterTable(origin, hover);
        var widgets = ReadWidgets();
        var isOnline = ReadIsOnline();
        var corpse = players.FirstOrDefault(p => p.IsCorpse);

        return Observed("Snapshot", new GameSnapshot
        {
            Player = player,
            Map = map,
            Players = players,
            Corpse = corpse is null ? null : new PlayerCorpse(corpse.Position, corpse.IsHovered),
            Monsters = monsters,
            Corpses = corpses,
            Objects = ReadObjects(origin, hover),
            Inventory = ReadInventory(players, hover),
            Party = ReadParty(players),
            Hover = hover,
            Menus = ReadMenus(),
            Widgets = widgets,
            TerrorZones = ReadTerrorZones(isOnline),
            Quests = ReadQuests(),
            KeyBindings = ReadKeyBindings(),
            Game = ReadOnlineGameCore(),
            LegacyGraphics = ReadLegacyGraphics(),
            IsOnline = isOnline,
            IsInGame = ReadIsInGame(),
            IsInLobby = IsShown(widgets, LobbyPanel),
            IsInCharacterSelection = IsShown(widgets, CharacterSelectPanel),
            IsInCharacterCreation = IsShown(widgets, CharacterCreatePanel),
        });
    }

    /// <summary>
    /// True when the main player has a unit id, a position and an area: a quicker check than <see cref="IsInGame"/> that
    /// the player is in the world.
    /// </summary>
    public bool IsPlayerInWorld() => Source is { } source ? source.Read<bool>("PlayerInWorld") : Observed("PlayerInWorld",
        ReadPlayers(null).FirstOrDefault(p => p.IsMainPlayer) is { } p
        && p.Id.Value > 0 && p.Position.X > 0 && p.Position.Y > 0 && p.Area > 0);

    /// <summary>The unit under the mouse cursor, or null.</summary>
    public HoveredUnit? ReadHover()
    {
        if (Source is { } source)
            return source.Read<HoveredUnit?>("Hover");
        Span<byte> hover = stackalloc byte[12];
        Process.TryRead(Module(Offsets.Hover), hover);
        if (BitConverter.ToUInt16(hover) == 0)
            return Observed<HoveredUnit?>("Hover", null);
        return Observed<HoveredUnit?>("Hover", new HoveredUnit((UnitType)BitConverter.ToUInt32(hover[0x04..]), new UnitId(BitConverter.ToUInt32(hover[0x08..]))));
    }

    /// <summary>The open panels.</summary>
    // Where the panel flags say that the stash is open.
    private const int StashFlag = 0x18;

    private bool StashIsOpen => Process.ReadBytes(unchecked(Module(Offsets.UI) - UIFlagsBefore + StashFlag), 1)[0] != 0;

    /// <summary>
    /// The indices of the game's panel flags set now (the first 0x20 bytes of the row <see cref="ReadMenus"/> reads), for
    /// finding a panel's flag not named yet (an NPC's quest speech: 17 December 2026). Empty when replaying a recording.
    /// </summary>
    public IReadOnlyList<int> ReadPanelFlagsSet()
    {
        if (Source is not null)
            return [];
        var buffer = Process.ReadBytes(unchecked(Module(Offsets.UI) - UIFlagsBefore), 0x20);
        return [.. Enumerable.Range(0, buffer.Length).Where(i => buffer[i] != 0)];
    }

    public OpenMenus ReadMenus()
    {
        if (Source is { } source)
            return source.Read<OpenMenus>("Menus");
        // The panel flags start 0x14 bytes before the UI offset since Reign of the Warlock (d2go: 0xA before, the automap
        // flag at the offset itself); the panels kept their order. Observed in a running game: the inventory, automap and
        // waypoint panels set bytes 0x01, 0x0A and 0x13, the quest log 0x0E, and the loading screen 0x168 (d2go 0x16C).
        var buffer = Process.ReadBytes(unchecked(Module(Offsets.UI) - UIFlagsBefore), 0x16D);
        return Observed("Menus", new OpenMenus
        {
            Inventory = buffer[0x01] != 0,
            LoadingScreen = buffer[0x168] != 0, // d2go 0x16C; set during the loading screens of a running game
            NpcInteract = buffer[0x08] != 0,
            NpcShop = buffer[0x0B] != 0,
            Stash = buffer[StashFlag] != 0,
            Waypoint = buffer[0x13] != 0,
            MapShown = buffer[0x0A] != 0,
            SkillTree = buffer[0x04] != 0,
            Character = buffer[0x02] != 0,
            QuitMenu = buffer[0x09] != 0,
            Cube = buffer[0x19] != 0,
            SkillSelect = buffer[0x03] != 0,
            Anvil = buffer[0x0D] != 0,
            QuestLog = buffer[0x0E] != 0, // observed in Reign of the Warlock: set while the quest log is open
        });
    }

    /// <summary>
    /// The name of the character last played (d2go's "selected character"): it stays the last game's character while
    /// another is selected on the character screen; see <see cref="ReadCharacterSelectionName"/> for that one.
    /// </summary>
    public string ReadSelectedCharacterName() => Source is { } source ? source.Read<string>("SelectedCharacterName") : Observed("SelectedCharacterName", Process.ReadString(Module(SelectedCharacterNameAddress)));

    /// <summary>
    /// The name of the character selected on the character screen now (written over the last one: after "McDruidFace",
    /// selecting "Testing" left "Testing, a zero, ace"). Found in one build; check a name read from it before acting on it.
    /// </summary>
    public string ReadCharacterSelectionName() => Source is { } source ? source.Read<string>("CharacterSelectionName") : Observed("CharacterSelectionName", Process.ReadString(Module(CharacterSelectionNameAddress)));

    /// <summary>True when legacy graphics are on.</summary>
    public bool IsLegacyGraphics() => Source is { } source ? source.Read<bool>("LegacyGraphics") : Observed("LegacyGraphics", ReadLegacyGraphics());

    private bool ReadLegacyGraphics() => Process.ReadUInt64(Module(LegacyGraphicsAddress)) == 1;

    /// <summary>True when the Online tab of the character selection screen is selected.</summary>
    public bool IsOnline() => Source is { } source ? source.Read<bool>("IsOnline") : Observed("IsOnline", ReadIsOnline());

    private bool ReadIsOnline() => Process.ReadByte(Module(IsOnlineAddress)) == 1;

    /// <summary>
    /// True in a game: the player unit table holds the main player. (d2go read a flag at a fixed address, which Reign of
    /// the Warlock moved; the unit table is empty outside a game.)
    /// </summary>
    public bool IsInGame() => Source is { } source ? source.Read<bool>("IsInGame") : Observed("IsInGame", ReadIsInGame());

    private bool ReadIsInGame() => ReadPlayers(null).Any(p => p.IsMainPlayer); // d2go: the byte at 0x22D5D78

    /// <summary>The last game's name and password (marked outdated upstream), and the frame rate.</summary>
    public OnlineGameInfo ReadOnlineGame() => Source is { } source ? source.Read<OnlineGameInfo>("OnlineGame") : Observed("OnlineGame", ReadOnlineGameCore());

    private OnlineGameInfo ReadOnlineGameCore() => new(
        Process.ReadString(Module(LastGameAddress + 0x8)),
        Process.ReadString(Module(LastGameAddress + 0x60)),
        Process.ReadUInt32(Module(FpsAddress)));

    /// <summary>
    /// Where a unit's stats (its <c>+0x88</c>) hold the full list (base stats with every item, skill and aura bonus): at
    /// <c>+0xE8</c> since Reign of the Warlock (d2go reads <c>+0x88</c>, which now holds no list: their resistances and
    /// faster cast rate read 0, read in the game as fire 6, cold 33, lightning 14 on 2026-12-02).
    /// </summary>
    internal const nuint FullStatsOffset = 0xE8;

    /// <summary>
    /// The stat list at <paramref name="header"/>: a pointer to 8-byte entries (layer u16, id u16, value u32) and a 64-bit
    /// count. Some stats are rescaled (see <see cref="ScaleStat"/>).
    /// </summary>
    internal StatList ReadStatList(nuint header) => ReadStatList(header, ScaleStat);

    /// <summary>The stat list at <paramref name="header"/> with every value as the game stores it.</summary>
    internal StatList ReadRawStatList(nuint header) => ReadStatList(header, (_, raw) => unchecked((int)raw));

    /// <summary>True for a stat whose rescaled value (<see cref="ScaleStat"/>) no longer tells what an item's line says.</summary>
    internal static bool IsRescaledWithLoss(StatId id) =>
        id is StatId.ColdLength or StatId.PoisonLength or StatId.ReplenishDurability or StatId.ReplenishQuantity
            or (>= StatId.DefensePerLevel and <= StatId.FindGemsPerLevel);

    private StatList ReadStatList(nuint header, Func<StatId, uint, int> scale)
    {
        var list = Process.ReadPointer(header);
        var count = Process.ReadUInt64(unchecked(header + 0x08));
        if (count == 0 || count > MaxStats)
            return StatList.Empty;

        var buffer = Process.ReadBytes(list, (int)count * 8).AsSpan();
        var stats = new Stat[count];
        for (var i = 0; i < stats.Length; i++)
        {
            var entry = buffer[(i * 8)..];
            var id = (StatId)BitConverter.ToInt16(entry[0x2..]);
            stats[i] = new Stat(id, scale(id, BitConverter.ToUInt32(entry[0x4..])), BitConverter.ToUInt16(entry));
        }

        return new StatList(stats);
    }

    /// <summary>
    /// A stat's value from the game's 32-bit field: the field as a signed number, or for the stats d2go rescales, its
    /// formula on the unsigned field (saturated to the <see cref="int"/> range).
    /// </summary>
    internal static int ScaleStat(StatId id, uint raw)
    {
        long value;
        switch (id)
        {
            case StatId.Life:
            case StatId.MaxLife:
            case StatId.Mana:
            case StatId.MaxMana:
            case StatId.Stamina:
            case StatId.MaxStamina:
                value = raw >> 8;
                break;
            case StatId.ColdLength:
            case StatId.PoisonLength:
                value = raw / 25;
                break;
            case StatId.DeadlyStrikePerLevel:
                value = (long)(raw / .8);
                break;
            case StatId.HitCausesMonsterToFlee:
                value = (long)(raw / 1.28);
                break;
            case StatId.AttackRatingUndeadPerLevel:
                value = raw / 2;
                break;
            case StatId.MagicFindPerLevel:
            case StatId.ExtraGoldPerLevel:
            case StatId.DamageDemonPerLevel:
            case StatId.DamageUndeadPerLevel:
            case StatId.DefensePerLevel:
            case StatId.MaxDamagePerLevel:
            case StatId.MaxDamagePercentPerLevel:
            case StatId.StrengthPerLevel:
            case StatId.DexterityPerLevel:
            case StatId.VitalityPerLevel:
            case StatId.ThornsPerLevel:
                value = Math.Max(raw / 8, 1);
                break;
            case StatId.LifePerLevel:
            case StatId.ManaPerLevel:
                value = Math.Max(raw / 2048, 1);
                break;
            case StatId.ReplenishDurability:
            case StatId.ReplenishQuantity:
                value = raw == 0 ? 0 : Math.Max(2 / raw, 1);
                break;
            case StatId.RegenStaminaPerLevel:
                value = (long)raw * 10;
                break;
            case StatId.LevelRequirePercent:
                value = -(long)raw;
                break;
            case StatId.AttackRatingPerLevel:
                value = Math.Max(raw, 15);
                break;
            default:
                return unchecked((int)raw);
        }

        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }

    // Units are listed nearest to the player first; equal distances keep the game's table order.
    private static IReadOnlyList<T> NearestFirst<T>(List<T> items, Func<T, Point> position, Point origin) =>
        items.OrderBy(i => position(i).DistanceSquaredTo(origin)).ToArray();

    private static IReadOnlyDictionary<TKey, TValue> Freeze<TKey, TValue>(Dictionary<TKey, TValue> values)
        where TKey : notnull => values.ToFrozenDictionary(values.Comparer);
}
