using System.Buffers.Binary;
using System.Text;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

public sealed partial class GameReader
{
    // Relative to the module base: the bytes of the character's save, as the game last wrote them to its file (found by a search of the module for the
    // file's own bytes, all 2,911 the same, and watched while the character played: renewed in the moment the file is; docs/memory.md says how to find it again).
    internal const nuint SaveAddress = 0x19D6578;

    // The places in it, those of the save file's version 105.
    private const uint SaveMark = 0xAA55AA55;
    private const int MercenaryDeadAt = 161, MercenaryIdAt = 163, MercenaryTypeAt = 169, MercenaryExperienceAt = 171, SaveNameAt = 299, SaveNameLength = 16;
    private const int SaveQuestsAt = 403, SaveQuestsHeader = 10, SaveQuestsLength = 96;
    private const int SaveWaypointsAt = SaveQuestsAt + SaveQuestsHeader + 3 * SaveQuestsLength, SaveWaypointsHeader = 8, SaveWaypointsLength = 24;
    internal const int SaveRead = SaveWaypointsAt + SaveWaypointsHeader + 3 * SaveWaypointsLength;

    // The word of Akara's reset among a difficulty's quest words, and its bits (of eight characters' three difficulties: 0x8001 after it, 0x8002 before, else 0).
    private const int ResetWord = 41;

    /// <summary>
    /// What the game holds ready for the character's save file: their quests and waypoints in every difficulty, Akara's reset and their
    /// mercenary; null when it holds none (no game was entered yet) or it is laid out in a way not known.
    /// </summary>
    /// <remarks>
    /// Of the character who played last: <see cref="CharacterSave.Name"/> says who. As old as the last save (see <see cref="CharacterSave"/>).
    /// </remarks>
    public CharacterSave? ReadSave() =>
        Source is { } source ? source.Read<CharacterSave?>("Save") : Observed("Save", ParseSave(Process.ReadBytes(Module(SaveAddress), SaveRead)));

    /// <summary>The save as <see cref="ReadSave"/> reads it when it is <paramref name="character"/>'s; null for another's, or none.</summary>
    /// <param name="character">The name of who plays.</param>
    public CharacterSave? ReadSaveOf(string? character) =>
        character is { Length: > 0 } && ReadSave() is { } save && string.Equals(save.Name, character, StringComparison.Ordinal) ? save : null;

    /// <summary>The save in <paramref name="bytes"/> (its first <see cref="SaveRead"/>); null when they are no save.</summary>
    internal CharacterSave? ParseSave(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < SaveRead || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != SaveMark
            || !bytes[SaveQuestsAt..].StartsWith("Woo!"u8) || !bytes[SaveWaypointsAt..].StartsWith("WS"u8))
            return null;
        var name = bytes.Slice(SaveNameAt, SaveNameLength);
        var end = name.IndexOf((byte)0);
        if (end == 0)
            return null;
        var progress = new List<SavedProgress>();
        for (var difficulty = 0; difficulty < 3; difficulty++)
        {
            var quests = bytes.Slice(SaveQuestsAt + SaveQuestsHeader + difficulty * SaveQuestsLength, SaveQuestsLength);
            var reset = BinaryPrimitives.ReadUInt16LittleEndian(quests[(ResetWord * 2)..]);
            progress.Add(new SavedProgress(
                ParseQuests(quests[2..]),
                WaypointsOf(bytes.Slice(SaveWaypointsAt + SaveWaypointsHeader + difficulty * SaveWaypointsLength + 2, 5)),
                (reset & 1) != 0 ? StatReset.Used : (reset & 2) != 0 ? StatReset.Offered : StatReset.None));
        }

        return new CharacterSave(
            Encoding.UTF8.GetString(end < 0 ? name : name[..end]),
            progress,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[MercenaryIdAt..]) == 0
                ? null
                : new SavedMercenary(BinaryPrimitives.ReadUInt16LittleEndian(bytes[MercenaryTypeAt..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes[MercenaryExperienceAt..]), bytes[MercenaryDeadAt] != 0));
    }

    // One bit for each waypoint, by the levels' Waypoint column.
    private List<AreaId> WaypointsOf(ReadOnlySpan<byte> bits)
    {
        var areas = new List<AreaId>();
        foreach (var level in Database.Levels)
        {
            if (level.Waypoint < bits.Length * 8 && (bits[level.Waypoint / 8] >> (level.Waypoint % 8) & 1) != 0)
                areas.Add(level.Id);
        }

        return areas;
    }
}
