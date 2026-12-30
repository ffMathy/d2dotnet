// Memory layout from d2go pkg/memory/process.go (widgets), roster.go, quests.go, keybindings.go and terrorzones.go
// (github.com/hectorgimenez/d2go, MIT, (c) 2023 Héctor Giménez).

using System.Collections.Immutable;
using System.Buffers.Binary;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

public sealed partial class GameReader
{
    internal const string LobbyPanel = "LobbyBackgroundPanel";
    internal const string CharacterSelectPanel = "CharacterSelectPanel";
    internal const string CharacterCreatePanel = "CharacterCreatePanel";
    internal const string NpcDialogPanel = "NpcDialogPanel";
    internal const string ScrollSpeechPanel = "ScrollSpeechPanel";

    // keybindings.go, relative to the module base: the key binding blob and the skill hotkey blob.
    internal const nuint KeyBindingsAddress = 0x19E95F4; // d2go 0x1DFA914 before Reign of the Warlock
    internal const nuint SkillKeyBindingsAddress = 0x1E12330; // d2go 0x21E29B0 before Reign of the Warlock

    // Where each quest's status word starts in the quest buffer, after its first 2 bytes (Act I's introduction).
    internal static readonly ImmutableArray<(QuestId Quest, int Start)> QuestBytes =
    [
        (QuestId.Act1DenOfEvil, 0),
        (QuestId.Act1SistersBurialGrounds, 2),
        (QuestId.Act1ToolsOfTheTrade, 4),
        (QuestId.Act1TheSearchForCain, 6),
        (QuestId.Act1TheForgottenTower, 8),
        (QuestId.Act1SistersToTheSlaughter, 10),
        (QuestId.Act2RadamentsLair, 16),
        (QuestId.Act2TheHoradricStaff, 18),
        (QuestId.Act2TaintedSun, 20),
        (QuestId.Act2ArcaneSanctuary, 22),
        (QuestId.Act2TheSummoner, 24),
        (QuestId.Act2TheSevenTombs, 26),
        (QuestId.Act3LamEsensTome, 32),
        (QuestId.Act3KhalimsWill, 34),
        (QuestId.Act3BladeOfTheOldReligion, 36),
        (QuestId.Act3TheGoldenBird, 38),
        (QuestId.Act3TheBlackenedTemple, 40),
        (QuestId.Act3TheGuardian, 42),
        (QuestId.Act4TheFallenAngel, 48),
        (QuestId.Act4TerrorsEnd, 50),
        (QuestId.Act4HellForge, 52),
        (QuestId.Act5SiegeOnHarrogath, 68),
        (QuestId.Act5RescueOnMountArreat, 70),
        (QuestId.Act5PrisonOfIce, 72),
        (QuestId.Act5BetrayalOfHarrogath, 74),
        (QuestId.Act5RiteOfPassage, 76),
        (QuestId.Act5EveOfDestruction, 78),
    ];

    /// <summary>The party: the main player first (when in a game), then the party list linked at <c>+0x148</c>.</summary>
    /// <remarks>
    /// The game does not update a member's area and position while they are in town, so a member that is also a player
    /// unit of the game, with the same name, takes them from that unit.
    /// </remarks>
    public IReadOnlyList<PartyMember> ReadParty() => Source is { } source ? source.Read<IReadOnlyList<PartyMember>>("Party") : Observed("Party", ReadParty(ReadPlayers(null)));

    internal IReadOnlyList<PartyMember> ReadParty(IReadOnlyList<PlayerUnit> players)
    {
        var party = new List<PartyMember>();
        if (players.FirstOrDefault(p => p.IsMainPlayer) is { } main)
            party.Add(new PartyMember(main.Name, main.Area, main.Position));
        if (Offsets.Roster is not { } roster)
            return party; // without the roster offset, only the main player is known

        unchecked
        {
            // The first entry is the main player's: skip it.
            var member = Process.ReadPointer(Process.ReadPointer(Module(roster)) + 0x148);
            for (var n = 0; member != 0 && n < MaxListLength; n++)
            {
                var name = Process.ReadString(member, 16);
                var unit = players.FirstOrDefault(p => p.Name == name);
                party.Add(unit is not null
                    ? new PartyMember(name, unit.Area, unit.Position)
                    : new PartyMember(
                        name,
                        (AreaId)Process.ReadUInt32(member + 0x5C),
                        new Point((int)Process.ReadUInt32(member + 0x60), (int)Process.ReadUInt32(member + 0x64))));
                member = Process.ReadPointer(member + 0x148);
            }
        }

        return party;
    }

    /// <summary>The status of every quest, from the quest buffer.</summary>
    /// <remarks>
    /// The buffer has the layout of a save file's quest block: a 16-bit little-endian word per quest, the act's
    /// introduction first. d2go skipped 3 bytes and read each quest big-endian, which takes a quest's high byte and the
    /// next quest's low byte: bit 12 (<see cref="QuestStatusExtensions.IsCompleted"/>) came out right, the others did not.
    /// </remarks>
    public IReadOnlyDictionary<QuestId, QuestStatus> ReadQuests()
    {
        if (Source is { } source)
            return source.Read<IReadOnlyDictionary<QuestId, QuestStatus>>("Quests");
        var buffer = Process.ReadPointer(Process.ReadPointer(Module(QuestsAddress)));
        return Observed("Quests", ParseQuests(Process.ReadBytes(buffer, 84).AsSpan(2)));
    }

    /// <summary>The acts whose people have greeted the character, on the difficulty played: the introduction of each act but the last, in the quest buffer. None from a recording, which does not hold them.</summary>
    /// <remarks>Set before any quest of the act is begun: Kessra's Act III on Hell had it with all six quests untouched, once Hratli had been spoken to.</remarks>
    public IReadOnlyList<ActId> ReadIntroducedActs() =>
        Source is not null ? [] : ParseIntroducedActs(Process.ReadBytes(Process.ReadPointer(Process.ReadPointer(Module(QuestsAddress))), 84));

    /// <summary>The introduced acts from the whole quest buffer: a word for the introduction, one for each of six quests, and one for the end of the act. Act V's word is laid out otherwise and is not told.</summary>
    internal static IReadOnlyList<ActId> ParseIntroducedActs(ReadOnlySpan<byte> bytes)
    {
        var acts = new List<ActId>();
        foreach (var act in (ReadOnlySpan<ActId>)[ActId.Act1, ActId.Act2, ActId.Act3, ActId.Act4])
            if (((int)act - (int)ActId.Act1) * 16 is var start && start + 2 <= bytes.Length && (bytes[start] & 1) != 0)
                acts.Add(act);
        return acts;
    }

    /// <summary>The status of every quest from the quest words (the quest buffer after its first 2 bytes, 82 bytes or more).</summary>
    internal static IReadOnlyDictionary<QuestId, QuestStatus> ParseQuests(ReadOnlySpan<byte> bytes)
    {
        var quests = new Dictionary<QuestId, QuestStatus>();
        foreach (var (quest, start) in QuestBytes)
            quests[quest] = (QuestStatus)BinaryPrimitives.ReadUInt16LittleEndian(bytes[start..]);
        return Freeze(quests);
    }

    /// <summary>The terrorized areas: the non-zero entries of the eight area ids at the online or offline terror zone address.</summary>
    public IReadOnlyList<AreaId> ReadTerrorZones() => Source is { } source ? source.Read<IReadOnlyList<AreaId>>("TerrorZones") : Observed("TerrorZones", ReadTerrorZones(ReadIsOnline()));

    internal IReadOnlyList<AreaId> ReadTerrorZones(bool online)
    {
        var buffer = Process.ReadBytes(Module(online ? GameOffsets.TerrorZonesOnline : GameOffsets.TerrorZonesOffline), 8 * 4).AsSpan();
        var areas = new List<AreaId>();
        for (var i = 0; i < 8; i++)
        {
            var area = BinaryPrimitives.ReadUInt32LittleEndian(buffer[(i * 4)..]);
            if (area != 0)
                areas.Add((AreaId)area);
        }

        return areas;
    }

    /// <summary>The key bindings. Each key is two bytes; the offsets in the 0x500-byte binding blob are d2go's.</summary>
    /// <summary>
    /// Where the game keeps the skill bound to hotkey slot <paramref name="slot"/> (0 to 15): an entry of 0x1c bytes, the
    /// skill id first, at +4 the unit id of the item whose charges it is (all ones for a skill of the character's own) and at +8 the button its key puts it on: 0 the right one, 1 the left (as in an empty slot). Writing a skill there binds it, as
    /// the skill selection's hover and key would (the game then selects it with the slot's key).
    /// </summary>
    public nuint SkillKeyBindingAddress(int slot) => Module(SkillKeyBindingsAddress) + (nuint)(slot * 0x1c);

    public KeyBindings ReadKeyBindings()
    {
        if (Source is { } source)
            return source.Read<KeyBindings>("KeyBindings");
        var blob = Process.ReadBytes(Module(KeyBindingsAddress), 0x500);
        var skillBlob = Process.ReadBytes(Module(SkillKeyBindingsAddress), 0x500);

        // The skill id is the low 16 bits of a 32-bit value.
        SkillId SkillAt(int slot) => (SkillId)BinaryPrimitives.ReadInt16LittleEndian(skillBlob.AsSpan(slot * 0x1c));

        UnitId? ItemAt(int slot) =>
            SkillAt(slot) != SkillId.None && BinaryPrimitives.ReadUInt32LittleEndian(skillBlob.AsSpan((slot * 0x1c) + 4)) is var item and not uint.MaxValue ? new UnitId(item) : null;

        bool LeftAt(int slot) => SkillAt(slot) != SkillId.None && skillBlob[(slot * 0x1c) + 8] == 1;

        var skills = new SkillBinding[KeyBindings.SkillSlots];
        for (var i = 0; i < 7; i++)
            skills[i] = new SkillBinding(SkillAt(i), KB(blob, 0x118 + (i * 0x14), 0x119 + (i * 0x14), 0x122 + (i * 0x14), 0x123 + (i * 0x14))) { Left = LeftAt(i), Item = ItemAt(i) };
        for (var i = 0; i < 9; i++)
            skills[i + 7] = new SkillBinding(SkillAt(i + 7), KB(blob, 0x384 + (i * 0x14), 0x385 + (i * 0x14), 0x38e + (i * 0x14), 0x38f + (i * 0x14))) { Left = LeftAt(i + 7), Item = ItemAt(i + 7) };

        var belt = new KeyBinding[KeyBindings.BeltSlots];
        for (var i = 0; i < belt.Length; i++)
            belt[i] = KB(blob, 0x1b8 + (i * 0x14), 0x1b9 + (i * 0x14), 0x1c2 + (i * 0x14), 0x1c3 + (i * 0x14));

        return Observed("KeyBindings", new KeyBindings
        {
            CharacterScreen = KB(blob, 0x00, 0x01, 0xa, 0xb),
            Inventory = KB(blob, 0x14, 0x15, 0x1e, 0x1f),
            HoradricCube = KB(blob, 0x4b0, 0x4b1, 0x4ba, 0x4bb),
            PartyScreen = KB(blob, 0x28, 0x29, 0x32, 0x33),
            MercenaryScreen = KB(blob, 0x438, 0x439, 0x442, 0x443),
            MessageLog = KB(blob, 0x3c, 0x3d, 0x46, 0x47),
            QuestLog = KB(blob, 0x50, 0x51, 0x5a, 0x5b),
            HelpScreen = KB(blob, 0x78, 0x79, 0x82, 0x83),
            SkillTree = KB(blob, 0xf0, 0xf1, 0xfa, 0xfb),
            SkillSpeedBar = KB(blob, 0x104, 0x105, 0x10e, 0x10f),
            Skills = skills,
            SelectPreviousSkill = KB(blob, 0x2f8, 0x2f9, 0x302, 0x303),
            SelectNextSkill = KB(blob, 0x30c, 0x30d, 0x316, 0x317),
            ShowBelt = KB(blob, 0x1a4, 0x1a5, 0x1ae, 0x1af),
            UseBelt = belt,
            SwapWeapons = KB(blob, 0x35c, 0x35d, 0x366, 0x367),
            Chat = KB(blob, 0x64, 0x65, 0x6e, 0x6f),
            Run = KB(blob, 0x294, 0x295, 0x29e, 0x29f),
            ToggleRunWalk = KB(blob, 0x2a8, 0x2a9, 0x2b2, 0x2b3),
            StandStill = KB(blob, 0x2bc, 0x2bd, 0x2c6, 0x2c7),
            ForceMove = KB(blob, 0x49c, 0x49d, 0x4a6, 0x4a7),
            ShowItems = KB(blob, 0x2d0, 0x2d1, 0x2da, 0x2db),
            ShowPortraits = KB(blob, 0x348, 0x349, 0x352, 0x353),
            Automap = KB(blob, 0x8c, 0x8d, 0x96, 0x97),
            CenterAutomap = KB(blob, 0xa0, 0xa1, 0xaa, 0xab),
            FadeAutomap = KB(blob, 0xb4, 0xb5, 0xbe, 0xbf),
            PartyOnAutomap = KB(blob, 0xc8, 0xc9, 0xd2, 0xd3),
            NamesOnAutomap = KB(blob, 0xdc, 0xdd, 0xe6, 0xe7),
            ToggleMiniMap = KB(blob, 0x370, 0x371, 0x37a, 0x37b),
            SayHelp = KB(blob, 0x208, 0x209, 0x212, 0x213),
            SayFollowMe = KB(blob, 0x21c, 0x21d, 0x226, 0x227),
            SayThisIsForYou = KB(blob, 0x230, 0x231, 0x23a, 0x23b),
            SayThanks = KB(blob, 0x244, 0x245, 0x24e, 0x24f),
            SaySorry = KB(blob, 0x258, 0x259, 0x262, 0x263),
            SayBye = KB(blob, 0x26c, 0x26d, 0x276, 0x277),
            SayNowYouDie = KB(blob, 0x280, 0x281, 0x28a, 0x28b),
            SayRetreat = KB(blob, 0x44c, 0x44d, 0x456, 0x457),
            ClearScreen = KB(blob, 0x2e4, 0x2e5, 0x2ee, 0x2ef),
            ClearMessages = KB(blob, 0x320, 0x321, 0x32a, 0x32b),
            Zoom = KB(blob, 0x474, 0x475, 0x47e, 0x47f),
            LegacyToggle = KB(blob, 0x488, 0x489, 0x492, 0x493),
        });
    }

    // The two keys of a binding: bytes a and b, then c and d, of the blob.
    private static KeyBinding KB(byte[] blob, int a, int b, int c, int d) =>
        new(new Key(blob[a], blob[b]), new Key(blob[c], blob[d]));

    /// <summary>
    /// The child widgets of the panel manager, by name; empty when the panel manager cannot be read. Children without a
    /// name are left out; of two children with the same name, the later one is kept.
    /// </summary>
    public IReadOnlyDictionary<string, Widget> ReadWidgets()
    {
        if (Source is { } source)
            return source.Read<IReadOnlyDictionary<string, Widget>>("Widgets");
        var widgets = new Dictionary<string, Widget>(StringComparer.Ordinal);
        var panelManager = Process.ReadPointer(Module(Offsets.PanelManager));
        if (ReadWidgetContainer(panelManager, full: true) is not { } container || container.ChildCount > MaxListLength)
            return Observed("Widgets", Freeze(widgets));

        for (var i = 0u; i < container.ChildCount; i++)
        {
            var child = Process.ReadPointer(unchecked(container.ChildList + (i * 8)));
            if (ReadWidgetContainer(child, full: false) is { } w)
                widgets[w.Widget.Name] = w.Widget;
        }

        return Observed("Widgets", Freeze(widgets));
    }

    /// <summary>
    /// The text the open shop last showed over one of its goods, the price its last line ("War Scythe\nCost: 27179"); null
    /// when no shop's panel is there or it has shown none. It stays after the cursor has left the goods.
    /// </summary>
    // (Found 2026-12-14 from the text itself: the grid of the panel VendorPanelLayout holds it at +0x558, its length at
    // +0x568; a widget's children are at +0x58, their count at +0x60, as the panel manager's are.)
    public string? ReadShopTooltip() => ShopTooltip(out _);

    /// <summary>
    /// Where the shop's text over its goods was looked for, and what was found: the vendor panel (or the names of the
    /// panels there were), its grid (or its children's names), the text's length. For a price that could not be read.
    /// </summary>
    public string DescribeShopTooltip()
    {
        if (Source is not null)
            return "a recorded game";
        var text = ShopTooltip(out var found);
        return text is null ? found : $"{found}; the text: \"{text.ReplaceLineEndings(" | ")}\"";
    }

    private string? ShopTooltip(out string found)
    {
        found = "";
        if (Source is not null)
            return null;
        unchecked
        {
            List<string> names = [];
            nuint Child(nuint widget, Func<string, bool> named)
            {
                names.Clear();
                var (list, count) = (Process.ReadPointer(widget + 0x58), Process.ReadUInt32(widget + 0x60));
                for (var i = 0u; i < count && count <= MaxListLength; i++)
                {
                    var child = Process.ReadPointer(list + (i * 8));
                    if (child != 0 && ReadWidgetContainer(child, full: false) is { } w)
                    {
                        if (named(w.Widget.Name))
                            return child;
                        names.Add(w.Widget.Name);
                    }
                }

                return 0;
            }

            var manager = Process.ReadPointer(Module(Offsets.PanelManager));
            if (manager == 0)
            {
                found = "no panel manager";
                return null;
            }

            if (Child(manager, n => n.StartsWith("VendorPanelLayout", StringComparison.Ordinal)) is not (var panel and not 0))
            {
                found = $"no VendorPanelLayout among the panels ({string.Join(", ", names)})";
                return null;
            }

            if (Child(panel, n => n == "grid") is not (var grid and not 0))
            {
                found = $"no grid in the VendorPanelLayout ({string.Join(", ", names)})";
                return null;
            }

            var (text, length) = (Process.ReadPointer(grid + 0x558), Process.ReadUInt32(grid + 0x568));
            found = $"the VendorPanelLayout's grid, its text at 0x{text:X} of length {length}";
            return text == 0 || length is 0 or > 2000 ? null : Process.ReadString(text, (int)length);
        }
    }

    /// <summary>
    /// The texts the game's interface holds that <paramref name="wanted"/> accepts, where they are: the path of widget names
    /// from the panel manager, the offset in the widget of the text's pointer (its length 0x10 after it, as the shop's
    /// tooltip has them), and the text. To find where a panel keeps a text (the quest log's line of a quest).
    /// </summary>
    /// <param name="wanted">Whether a text (the third) at an offset (the second) of a widget (its path, the first) is one looked for.</param>
    /// <param name="depth">How deep under the panel manager to look.</param>
    public IReadOnlyList<(string Path, int Offset, string Text)> FindWidgetTexts(Func<string, int, string, bool> wanted, int depth = 10)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var found = new List<(string, int, string)>();
        if (Source is not null)
            return found;
        var manager = Process.ReadPointer(Module(Offsets.PanelManager));
        if (manager == 0)
            return found;
        var seen = new HashSet<nuint>();
        void Walk(nuint widget, string path, int left)
        {
            if (widget == 0 || !seen.Add(widget) || found.Count > 200)
                return;
            unchecked
            {
                for (var offset = 0; offset < 0x800; offset += 8)
                {
                    var (text, length) = (Process.ReadPointer(widget + (nuint)offset), Process.ReadUInt32(widget + (nuint)offset + 0x10));
                    if (text == 0 || length is < 8 or > 600)
                        continue;
                    var read = Process.ReadString(text, (int)length);
                    if (read.Length > 0 && wanted(path, offset, read))
                        found.Add((path, offset, read));
                }

                if (left == 0)
                    return;
                var (list, count) = (Process.ReadPointer(widget + 0x58), Process.ReadUInt32(widget + 0x60));
                for (var i = 0u; i < count && count <= MaxListLength; i++)
                {
                    var child = Process.ReadPointer(list + (i * 8));
                    if (child != 0 && ReadWidgetContainer(child, full: false) is { } w)
                        Walk(child, $"{path}/{w.Widget.Name}", left - 1);
                }
            }
        }

        Walk(manager, "", depth);
        return found;
    }

    /// <summary>
    /// The texts of one panel, from its first widget to its last: each with the way to its widget from the panel (its name and its place
    /// among its siblings at every step, so that two rows of a list are told apart). Empty when the panel is not there.
    /// </summary>
    /// <param name="panel">The panel's name, as in <see cref="ReadWidgets"/>.</param>
    /// <param name="depth">How deep under it to look.</param>
    public IReadOnlyList<(string Path, string Text)> ReadPanelTexts(string panel, int depth = 8)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var found = new List<(string, string)>();
        if (Source is not null || Process.ReadPointer(Module(Offsets.PanelManager)) is not (var manager and not 0))
            return found;
        var seen = new HashSet<nuint>();
        void Walk(nuint widget, string path, int left)
        {
            if (!seen.Add(widget) || found.Count > 400)
                return;
            unchecked
            {
                for (var offset = 0; path.Length > 0 && offset < 0x800; offset += 8)
                {
                    var (text, length) = (Process.ReadPointer(widget + (nuint)offset), Process.ReadUInt32(widget + (nuint)offset + 0x10));
                    if (text != 0 && length is >= 2 and <= 600 && Process.ReadString(text, (int)length) is { Length: >= 2 } read && read.All(c => !char.IsControl(c) || c == '\n'))
                        found.Add((path, read));
                }

                if (left == 0)
                    return;
                var (list, count) = (Process.ReadPointer(widget + 0x58), Process.ReadUInt32(widget + 0x60));
                for (var i = 0u; i < count && count <= MaxListLength; i++)
                {
                    var child = Process.ReadPointer(list + (i * 8));
                    if (child != 0 && ReadWidgetContainer(child, full: false) is { } w && (path.Length > 0 || w.Widget.Name == panel))
                        Walk(child, $"{path}/{w.Widget.Name}[{i}]", left - 1);
                }
            }
        }

        Walk(manager, "", depth + 1);
        return found;
    }

    /// <summary>The price in a text the shop shows (the number on its "Cost: " line); null when it has none.</summary>
    public static int? PriceIn(string? tooltip)
    {
        const string Cost = "Cost: ";
        if (tooltip is null || tooltip.LastIndexOf(Cost, StringComparison.Ordinal) is not (var at and >= 0))
            return null;
        var digits = string.Concat(tooltip[(at + Cost.Length)..].TakeWhile(c => char.IsDigit(c) || c is '.' or ',').Where(char.IsDigit));
        return int.TryParse(digits, out var price) ? price : null;
    }

    /// <summary>True when the widget <paramref name="name"/> is active and visible.</summary>
    public bool IsWidgetShown(string name) => IsShown(ReadWidgets(), name);

    /// <summary>True while an NPC's speech scrolls over the game (their quest's, or a greeting): no menu is up until it is over or clicked away.</summary>
    // (Watched beside a playing bot, 23 December 2026 22:25:15: a click on Asheara showed NpcDialogPanel and ScrollSpeechPanel, no panel flag;
    // the next click took the speech down and NpcDialogPanel stood alone, the menu's flag 0x08 with it.)
    public bool IsNpcSpeaking() => IsWidgetShown(ScrollSpeechPanel);

    /// <summary>True while an NPC's menu is up ("Talk / Trade / Cancel"), told by its flag or, where the game sets none, by its panel.</summary>
    // (Meshif's after Duriel stood open with its flag down, "Sail East" in plain sight, and was clicked away three times: run3958 22:20:20.)
    public bool IsNpcMenuUp()
    {
        if (ReadMenus().NpcInteract)
            return true;
        var widgets = ReadWidgets();
        return IsShown(widgets, NpcDialogPanel) && !IsShown(widgets, ScrollSpeechPanel);
    }

    /// <summary>True in the lobby.</summary>
    public bool IsInLobby() => IsWidgetShown(LobbyPanel);

    /// <summary>True in the character selection screen.</summary>
    public bool IsInCharacterSelection() => IsWidgetShown(CharacterSelectPanel);

    /// <summary>True in the character creation screen.</summary>
    public bool IsInCharacterCreation() => IsWidgetShown(CharacterCreatePanel);

    private static bool IsShown(IReadOnlyDictionary<string, Widget> widgets, string name) =>
        widgets.TryGetValue(name, out var widget) && widget.IsShown;

    /// <summary>A widget container as the game lays it out (the lists other than the child list are not used).</summary>
    internal sealed record WidgetContainer(
        Widget Widget, uint NameLength, nuint ChildList, uint ChildCount, nuint List, uint ListCount, nuint List2, uint List2Count);

    /// <summary>
    /// The widget container at <paramref name="address"/>: name pointer at <c>+0x8</c>, name length at <c>+0x10</c>, active
    /// at <c>+0x50</c>, visible at <c>+0x51</c>; with <paramref name="full"/> also the lists of the name structure. Null
    /// when the name is empty.
    /// </summary>
    internal WidgetContainer? ReadWidgetContainer(nuint address, bool full)
    {
        unchecked
        {
            var namePtr = Process.ReadPointer(address + 0x8);
            var nameLength = Process.ReadUInt32(address + 0x10);
            var name = Process.ReadString(namePtr, (int)Math.Min(nameLength, (uint)GameProcess.MaxStringLength));
            if (name.Length == 0)
                return null;

            var widget = new Widget(name, IsActive: Process.ReadByte(address + 0x50) == 1, IsVisible: Process.ReadByte(address + 0x51) == 1);
            if (!full)
                return new WidgetContainer(widget, nameLength, 0, 0, 0, 0, 0, 0);

            return new WidgetContainer(
                widget,
                nameLength,
                ChildList: Process.ReadPointer(namePtr + 0x38),
                ChildCount: Process.ReadUInt32(namePtr + 0x40),
                List: Process.ReadPointer(namePtr + 0x68),
                ListCount: Process.ReadUInt32(namePtr + 0x78),
                List2: Process.ReadPointer(namePtr + 0x80),
                List2Count: Process.ReadUInt32(namePtr + 0x90));
        }
    }
}
