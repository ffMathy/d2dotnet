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
/// Remembered for each character while the bot runs, by what tells an item apart across
/// games (<see cref="RunewordPlanner.Fingerprint"/>); after a start, by what lies in the stash (<see cref="FoundInStash"/>). Unique and set items are not its matter: those are never sold.
/// </remarks>
public sealed partial class FormerGear
{
    /// <summary>The levels gained with the new gear after which the former is let go: at least one whole one.</summary>
    public const int LevelsOfProof = 2;

    // Worth less than this share of what took its place: let go at once.
    private const double WorthKeeping = 0.5;

    private readonly GearEvaluator _gear;
    private readonly Func<MainPlayer> _player;
    private readonly ILogger _logger;
    private readonly Dictionary<string, List<Kept>> _kept = [];
    private readonly HashSet<string> _lookedAtStash = [];

    /// <summary>The former gear of them that <paramref name="player"/> reads.</summary>
    /// <param name="gear">The slots, and what an item is worth to them.</param>
    /// <param name="player">Them: whose gear it is, and their level.</param>
    /// <param name="logger">The log lines.</param>
    public FormerGear(GearEvaluator gear, Func<MainPlayer> player, ILogger<FormerGear>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(player);
        (_gear, _player) = (gear, player);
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
            Log(_logger, $"The {item.Info?.Name ?? item.Class.ToString()} the character wore is kept until the character has gained {LevelsOfProof} levels without it.");
        }
    }

    /// <summary>
    /// The first look into the stash since the start: its best weapon and its best shield are taken for what the character wore before, unless worth
    /// less than half of what they wear now. Nothing else tells after a start what was put there to be kept.
    /// </summary>
    /// <param name="stashed">What lies on the character's own page, without what was parked there since the start.</param>
    /// <param name="worn">What they wear.</param>
    // (A wand with three levels of traps bought for 19,750 gold at 04:44:22, kept for two levels, and sold as left behind at 05:53:29, the bot started anew between; the one
    // with 114 mana that was worn after it at 06:14:46, two minutes after a start; run4495, run4496, 30 December 2026.)
    internal void FoundInStash(IEnumerable<Item> stashed, IReadOnlyList<Item> worn)
    {
        var player = _player();
        if (!_lookedAtStash.Add(player.Name))
            return;
        foreach (var ofSlot in stashed.Where(i => i.IsIdentified && !KeepPolicy.IsTreasure(i) && !i.IsQuestItem && !KeepPolicy.IsBroken(i))
                     .Select(i => (Item: i, Slot: _gear.SlotOf(i), Worth: _gear.Score(i, player.Class)))
                     .Where(i => i.Slot is GearSlot.Weapon or GearSlot.Shield && i.Worth > 0).GroupBy(i => i.Slot).ToList())
        {
            var (item, slot, worth) = ofSlot.MaxBy(i => i.Worth);
            if (Of(player).Exists(k => k.Slot == slot) || worth < WorthKeeping * (worn.FirstOrDefault(w => _gear.SlotOf(w) == slot) is { } now ? _gear.Score(now, player.Class) ?? 0 : 0))
                continue;
            Of(player).Add(new Kept(slot, player.Level, worth!.Value, false, RunewordPlanner.Fingerprint(item)));
            Log(_logger, $"The {item.Info?.Name ?? item.Class.ToString()} in the stash is taken for one the character wore before: kept until they have gained {LevelsOfProof} levels.");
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
        if (Of(_player()) is { Count: > 0 } kept)
            kept.RemoveAll(k => k.Item == RunewordPlanner.Fingerprint(item));
    }

    private static bool IsOver(Kept kept, MainPlayer player) => kept.Over || player.Level >= kept.Level + LevelsOfProof;

    private Kept? Find(MainPlayer player, Item item) =>
        Of(player) is { Count: > 0 } kept && _gear.SlotOf(item) is var slot and not GearSlot.None && kept.Exists(k => k.Slot == slot)
            ? kept.Find(k => k.Item == RunewordPlanner.Fingerprint(item))
            : null;

    private List<Kept> Of(MainPlayer player) => _kept.TryGetValue(player.Name, out var kept) ? kept : _kept[player.Name] = [];

    private sealed record Kept(GearSlot Slot, int Level, double Worth, bool Over, string Item);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
