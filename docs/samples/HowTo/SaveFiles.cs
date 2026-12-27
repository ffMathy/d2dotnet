using System.Diagnostics;
using D2SSharp.Enums;
using D2SSharp.Model;

namespace D2Dotnet.Docs.Samples.HowTo;

// (Inside the namespace, where D2Dotnet's own StatId and Difficulty would be found first.)
using Difficulty = D2SSharp.Enums.Difficulty;
using SavedCharacters = D2Dotnet.Game.SavedCharacters;
using StatId = D2SSharp.Enums.StatId;

internal static class SaveFiles
{
    #region Find
    /// <summary>The offline characters of this computer, and how far each may go.</summary>
    public static void ListCharacters()
    {
        foreach (var file in Directory.EnumerateFiles(SavedCharacters.Folder, "*.d2s"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            Console.WriteLine($"{name}: may play up to {SavedCharacters.HighestDifficulty(name)}");
        }

        Console.WriteLine($"Played last: {SavedCharacters.LastPlayed()}");
    }
    #endregion

    #region Open
    /// <summary>The save in <paramref name="file"/>, once it is known that it can be written back without losing anything.</summary>
    public static D2Save Open(string file)
    {
        var bytes = File.ReadAllBytes(file);
        if (!D2Save.VerifyChecksum(bytes))
            throw new InvalidDataException($"{file} is damaged, or was read while the game wrote it.");

        var save = D2Save.Read(bytes);
        if (!save.ToBytes().AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException($"{file} does not read back byte for byte: leave it alone.");
        return save;
    }
    #endregion

    #region Read
    /// <summary>What a save holds.</summary>
    public static void Print(D2Save save)
    {
        Console.WriteLine($"{save.Character.Preview.Name}: level {save.Character.Level} {save.Character.Class}, save version {save.Version}");
        Console.WriteLine($"Gold: {save.Stats.GetStat(StatId.Gold)} carried, {save.Stats.GetStat(StatId.StashGold)} in the stash");
        Console.WriteLine($"Points to spend: {save.Stats.GetStat(StatId.StatPoints)} stat, {save.Stats.GetStat(StatId.SkillPoints)} skill");

        for (var i = 0; i < save.Skills.SkillLevels.Length; i++)
            if (save.Skills.SkillLevels[i] > 0)
                Console.WriteLine($"Skill {save.Skills.GetSkillId(i)}: {save.Skills.SkillLevels[i]} points"); // (the id is the row of skills.txt)

        var den = save.Quests.GetQuests(Difficulty.Hell).ActI.DenOfEvil;
        Console.WriteLine($"Den of Evil in Hell: {(den.HasFlag(QuestFlags.RewardGranted) ? "done" : den == QuestFlags.None ? "not started" : "under way")}");

        foreach (var item in save.Items)
            Console.WriteLine($"{item.ItemCodeString}: {item.Quality}, item level {item.ItemLevel}, {item.Sockets.Count} in its sockets");
    }
    #endregion

    #region Items
    /// <summary>What the character and their mercenary wear, with every stat of it.</summary>
    public static void PrintWorn(D2Save save)
    {
        foreach (var item in save.Items.Where(i => i.Position.Mode == ItemMode.Equipped))
        {
            Console.WriteLine($"{item.Position.BodyLocation}: {item.ItemCodeString} ({item.Quality}), defence {item.Defense}, durability {item.Durability} of {item.MaxDurability}");
            foreach (var stat in item.Stats.Concat(item.RunewordStats ?? [])) // (a runeword's own stats are kept apart)
                Console.WriteLine($"  {stat.Id} {stat.Value}");
            foreach (var inside in item.Sockets)
                Console.WriteLine($"  in a socket: {inside?.ItemCodeString}");
        }

        var bag = save.Items.Where(i => i.Position is { Mode: ItemMode.Stored, StorePage: StorePage.Inventory });
        Console.WriteLine($"{bag.Count()} items in the bag, {save.MercItems?.Items?.Count ?? 0} on the mercenary");
    }
    #endregion

    #region Stash
    /// <summary>The tabs of the shared stash in <paramref name="file"/>.</summary>
    public static void PrintStash(string file)
    {
        foreach (var tab in D2StashSave.Read(File.ReadAllBytes(file)))
            Console.WriteLine($"{tab.TabType}: {tab.Items.Count} items, {tab.Gold} gold");
    }
    #endregion

    #region Edit
    /// <summary>Gold in the stash, and every skill point back to spend again.</summary>
    public static void Edit(D2Save save)
    {
        save.Stats.SetStat(StatId.StashGold, 500_000, 0); // (the game's cap is 2,500,000)

        var spent = save.Skills.SkillLevels.Sum(level => (int)level);
        Array.Clear(save.Skills.SkillLevels);
        save.Stats.SetStat(StatId.SkillPoints, save.Stats.GetStat(StatId.SkillPoints) + spent, 0);
    }

    /// <summary>The Den of Evil of Normal, never started.</summary>
    public static void ResetQuest(D2Save save) =>
        save.Quests.GetQuests(Difficulty.Normal).ActI.DenOfEvil = QuestFlags.None;
    #endregion

    #region EditItems
    /// <summary>Everything worn is whole again.</summary>
    public static void Repair(D2Save save)
    {
        foreach (var item in save.Items.Where(i => i.Position.Mode == ItemMode.Equipped && i.Durability is not null))
            item.Durability = item.MaxDurability;
    }

    /// <summary>Another value for a stat the item in this place has already.</summary>
    public static void SetItemStat(D2Save save, BodyLocation place, StatId stat, long value)
    {
        var item = save.Items.Single(i => i.Position.Mode == ItemMode.Equipped && i.Position.BodyLocation == place);
        item.Stats.Single(s => s.Id == stat).Value = value;
    }

    /// <summary>An item out of one character's stash into the same place of another's, which has to be free.</summary>
    public static void Move(Item item, D2Save from, D2Save to)
    {
        from.Items.Remove(item);
        to.Items.Add(item);
    }
    #endregion

    #region Write
    /// <summary>Writes <paramref name="save"/> to <paramref name="file"/>, after a copy of what is there was put into <paramref name="backups"/>.</summary>
    public static void Write(D2Save save, string file, string backups)
    {
        // The game writes the save every few seconds while the character is in a game, and would undo the edit.
        if (Process.GetProcessesByName("D2R").Length > 0)
            throw new InvalidOperationException("Close the game first.");

        var bytes = save.ToBytes(); // (the length and the checksum are worked out anew)
        if (!D2Save.Read(bytes).ToBytes().AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("The edited save does not read back: nothing written.");

        Directory.CreateDirectory(backups);
        File.Copy(file, Path.Combine(backups, $"{Path.GetFileNameWithoutExtension(file)}-{DateTime.Now:yyyyMMdd-HHmmss}.d2s"));
        File.WriteAllBytes(file, bytes);
    }
    #endregion

    #region Checksum
    /// <summary>The checksum of a character's save, as the game works it out.</summary>
    public static uint Checksum(ReadOnlySpan<byte> save)
    {
        uint sum = 0;
        for (var i = 0; i < save.Length; i++)
            sum = uint.RotateLeft(sum, 1) + (i is >= 12 and < 16 ? 0u : save[i]); // (its own four bytes count as 0)
        return sum;
    }
    #endregion
}
