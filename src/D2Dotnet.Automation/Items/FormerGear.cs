using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// The weapon, shield and runewords the character wore and has just replaced: not sold but kept in the stash, one for each slot (the
/// better one), until the character has gained two levels with what took their place. The weighing may be wrong, or be put right, and
/// what is kept is then worn again like any upgrade. (14 December 2026: their Leaf staff was sold the moment a dagger and a
/// shield were weighed better; their monsters took 1.4 times the attacks from then on.) A
/// runeword armour or helm worth less than half of what replaced it needs no such proof; a weapon or a shield always does (them
/// two-rune wand was sold 17 seconds after the Spirit that was only a stopgap went on).
/// </summary>
/// <remarks>
/// Remembered per character across restarts (<c>former-gear-&lt;character&gt;.txt</c>), by what tells an item apart across
/// games (<see cref="RunewordPlanner.Fingerprint"/>). Unique and set items are not its matter: those are never sold.
/// </remarks>
public sealed partial class FormerGear
{
    /// <summary>The levels gained with the new gear after which the former is let go: at least one whole one.</summary>
    public const int LevelsOfProof = 2;

    // Worth less than this share of what took its place: let go at once.
    private const double WorthKeeping = 0.5;

    private readonly GearEvaluator _gear;
    private readonly Func<MainPlayer> _player;
    private readonly DataFolder? _folder;
    private readonly ILogger _logger;
    private (string Of, List<Kept> Kept)? _kept;

    /// <summary>The former gear of them that <paramref name="player"/> reads.</summary>
    /// <param name="gear">The slots, and what an item is worth to them.</param>
    /// <param name="player">Them: whose gear it is, and their level.</param>
    /// <param name="folder">The folder of the file; null: forgotten with the bot.</param>
    /// <param name="logger">The log lines.</param>
    public FormerGear(GearEvaluator gear, Func<MainPlayer> player, DataFolder? folder = null, ILogger<FormerGear>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(player);
        (_gear, _player, _folder) = (gear, player, folder);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the character took off for <paramref name="on"/>: kept from now on, when it is a weapon, a shield or a runeword worth it.</summary>
    /// <param name="off">What came off.</param>
    /// <param name="on">What the character wears instead.</param>
    public void Replaced(IEnumerable<Item> off, Item on)
    {
        ArgumentNullException.ThrowIfNull(off);
        ArgumentNullException.ThrowIfNull(on);
        var player = _player();
        Forget(on);
        foreach (var item in off)
        {
            var slot = _gear.SlotOf(item);
            if (KeepPolicy.IsTreasure(item) || item.IsQuestItem || KeepPolicy.IsBroken(item) || !(item.IsRuneword || slot is GearSlot.Weapon or GearSlot.Shield)
                || _gear.Score(item, player.Class) is not { } worth
                || (slot is not (GearSlot.Weapon or GearSlot.Shield) && worth < WorthKeeping * (_gear.Score(on, player.Class) ?? 0)))
                continue;
            var kept = Of(player);
            if (kept.Exists(k => !k.Over && k.Slot == slot && k.Worth > worth))
                continue;
            for (var i = 0; i < kept.Count; i++)
                kept[i] = kept[i].Slot == slot ? kept[i] with { Over = true } : kept[i];
            kept.RemoveAll(k => k.Item == RunewordPlanner.Fingerprint(item));
            kept.Add(new Kept(slot, player.Level, worth, false, RunewordPlanner.Fingerprint(item)));
            Save(player, kept);
            Log(_logger, $"The {item.Info?.Name ?? item.Class.ToString()} the character wore is kept until the character has gained {LevelsOfProof} levels without it.");
        }
    }

    /// <summary>True for what the character wore before and keeps for now: neither sold nor dropped.</summary>
    public bool Holds(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var player = _player();
        return Find(player, item) is { } kept && !IsOver(kept, player);
    }

    /// <summary>The former gear among <paramref name="stashed"/> whose time is over (proven needless, or a better one is kept): to be sold.</summary>
    public IReadOnlyList<Item> LetGo(IEnumerable<Item> stashed)
    {
        ArgumentNullException.ThrowIfNull(stashed);
        var player = _player();
        return Of(player).Exists(k => IsOver(k, player)) ? stashed.Where(i => Find(player, i) is { } kept && IsOver(kept, player)).ToList() : [];
    }

    /// <summary>The item is former gear no more: worn again, sold, or no room for it.</summary>
    public void Forget(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var player = _player();
        var kept = Of(player);
        if (kept.Count > 0 && kept.RemoveAll(k => k.Item == RunewordPlanner.Fingerprint(item)) > 0)
            Save(player, kept);
    }

    private static bool IsOver(Kept kept, MainPlayer player) => kept.Over || player.Level >= kept.Level + LevelsOfProof;

    private Kept? Find(MainPlayer player, Item item) =>
        Of(player) is { Count: > 0 } kept && _gear.SlotOf(item) is var slot and not GearSlot.None && kept.Exists(k => k.Slot == slot)
            ? kept.Find(k => k.Item == RunewordPlanner.Fingerprint(item))
            : null;

    // "slot level worth over item" lines.
    private List<Kept> Of(MainPlayer player)
    {
        if (_kept is { } known && known.Of == player.Name)
            return known.Kept;
        List<Kept> kept = [];
        try
        {
            if (_folder is not null)
                kept.AddRange(DataFolder.ReadAllLines(PathOf(_folder, player)).Select(l => l.Split(' ', 5)).Where(p => p.Length == 5)
                    .Select(p => Enum.TryParse<GearSlot>(p[0], out var slot) && int.TryParse(p[1], out var level) && int.TryParse(p[2], out var worth) && bool.TryParse(p[3], out var over)
                        ? new Kept(slot, level, worth, over, p[4])
                        : null).OfType<Kept>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (None kept yet, or only a memory across restarts.)
        }

        _kept = (player.Name, kept);
        return kept;
    }

    private void Save(MainPlayer player, List<Kept> kept)
    {
        try
        {
            if (_folder is not null)
                DataFolder.WriteAllLines(PathOf(_folder, player), kept.Select(k => $"{k.Slot} {k.Level} {(int)k.Worth} {k.Over} {k.Item}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (As above.)
        }
    }

    private static string PathOf(DataFolder folder, MainPlayer player) => folder.PathOf(StoreKey.ForCharacter("former-gear", player.Name), ".txt");

    private sealed record Kept(GearSlot Slot, int Level, double Worth, bool Over, string Item);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
