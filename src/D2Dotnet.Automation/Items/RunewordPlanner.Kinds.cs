using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The kind of base a runeword is for, and the runes it may use. A two-handed weapon costs the whole other hand, so it is a
// base only when the runeword in it beats the same one in the best one-handed weapon together with a shield (2026-12-14, run
// 2697: Spirit made in a Claymore, +102, its four runes gone, while a Broad Sword's was +298); and no runeword uses up runes
// that a better one waits for.
public sealed partial class RunewordPlanner
{
    // Why a base was passed over, for the line about it; the bases told once a game.
    private readonly Dictionary<UnitId, string> _passedOver = [];

    private (string Key, Dictionary<string, RunewordPlan?> Plans)? _oneHanded;
    private (string Key, IReadOnlyList<(RunewordInfo? Runeword, Item Shield)> Shields)? _shields;
    private string _strengthTold = "";

    private static int CellsOf(Item @base) => (@base.Info?.InventoryWidth ?? 1) * (@base.Info?.InventoryHeight ?? 1);

    // True when the plan's base is of the wrong kind, or its runes are a better runeword's.
    private bool PassesOver(RunewordPlan plan, IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        if (!plan.ForMercenary && _gear.SlotOf(plan.Base) == GearSlot.Weapon && _gear.TakesBoth(worn.Player, plan.Base)
            && OneHanded(plan.Runeword, owned, worn) is { } better && better.Gain >= plan.Gain)
            return Because($"a {NameOf(plan.Base)} takes both hands: waiting for a one-handed base for {plan.Runeword.Name}, a {NameOf(better.Base)} for one ({better.Gain:+0;-0} beside a shield, {plan.Gain:+0;-0} in this)");
        var left = Without(owned, plan.Runeword.Runes);
        if (left is not null && Wanted().FirstOrDefault(w => w.Gain > plan.Gain && (w.Runeword != plan.Runeword || w.ForMercenary != plan.ForMercenary)
                && Without(owned, w.Runeword.Runes) is not null && Without(left, w.Runeword.Runes) is null) is { } waits
            && KeepsWaiting($"kept|{plan.Runeword.Name}|{plan.ForMercenary}|{waits.Runeword.Name}|{waits.ForMercenary}"))
            return Because($"the runes {plan.Runeword.Name} would take ({plan.Gain:+0;-0}) are kept for {waits.Runeword.Name} in a {NameOf(waits.Base)} for {(waits.ForMercenary ? "the mercenary" : "them")} ({waits.Gain:+0;-0})");
        return false;

        bool Because(string why)
        {
            if (!IsPlanned(plan.Base) && _passedOver.TryAdd(plan.Base.Id, why) && plan.Base.Location == ItemLocation.Inventory)
                Log(_logger, $"Runeword: {plan.Runeword.Name} not made: {why}.");
            return true;
        }
    }

    private static string NameOf(Item item) => item.Info?.Name ?? item.Class.ToString();

    // The runeword in the best one-handed weapon kind the character can hold now, with the best shield of theirs or of those their runes make
    // beside it; null when no such weapon takes it.
    private RunewordPlan? OneHanded(RunewordInfo runeword, IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        var key = KeyOf(owned, worn);
        if (_oneHanded is not { } known || known.Key != key)
            _oneHanded = known = (key, new Dictionary<string, RunewordPlan?>(StringComparer.Ordinal));
        if (known.Plans.TryGetValue(runeword.Key, out var plan))
            return plan;
        var (player, equipped) = (worn.Player, worn.Equipped);
        var sockets = runeword.Runes.Count;
        plan = _data.Items.Where(k => k.Type.Length > 0 && k.MaxSockets >= sockets && !k.IsQuest).Select(k => Planned(k, sockets))
            .Where(b => _gear.SlotOf(b) == GearSlot.Weapon && !_gear.TakesBoth(player, b) && Fits(runeword, b) && _gear.CanWear(player, b, worn.Gives))
            .Select(b =>
            {
                var made = Made(runeword, b);
                var beside = BesideOne(made, runeword, owned, worn);
                var alone = _gear.GainOf([made], player, equipped) ?? double.MinValue;
                return new RunewordPlan(runeword, b, Math.Max(alone, beside?.Gain ?? double.MinValue), ForMercenary: false) { Beside = beside?.Gain > alone ? beside?.Shield : null };
            })
            .MaxBy(p => (Math.Round(p.Gain), -CellsOf(p.Base)));
        return known.Plans[runeword.Key] = plan;
    }

    // The one-handed weapon made with the best shield there is for it: one the character has, or one their other runes make. Only while the
    // other hand is taken by a two-handed weapon (else the shield there is stays, and is weighed already).
    private (Item Shield, double Gain)? BesideOne(Item made, RunewordInfo runeword, IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        if (_gear.SlotOf(made) != GearSlot.Weapon || _gear.TakesBoth(worn.Player, made) || !worn.Equipped.Exists(e => _gear.SlotOf(e) == GearSlot.Weapon && _gear.TakesBoth(worn.Player, e)))
            return null;
        var left = Without(owned, runeword.Runes) ?? [];
        (Item Shield, double Gain)? best = null;
        foreach (var (word, shield) in Shields(owned, worn).Where(s => s.Runeword is null || Without(left, s.Runeword.Runes) is not null))
        {
            if (_gear.GainOf([made, shield], worn.Player, worn.Equipped) is { } gain && gain > (best?.Gain ?? double.MinValue))
                best = (shield, gain);
        }

        return best;
    }

    // The shields to be had: theirs, and the best kind for each shield runeword their runes make.
    private IReadOnlyList<(RunewordInfo? Runeword, Item Shield)> Shields(IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        var key = KeyOf(owned, worn);
        if (_shields is { } known && known.Key == key)
            return known.Shields;
        var player = worn.Player;
        List<(RunewordInfo? Runeword, Item Shield)> shields = [.. worn.Hands.Where(h => _gear.SlotOf(h) == GearSlot.Shield).Select(h => ((RunewordInfo?)null, h))];
        foreach (var word in Makeable(owned))
        {
            var level = word.Runes.Max(r => _data.Items.Find(r)?.RequiredLevel ?? 0);
            if (level <= player.Level && _data.Items.Where(k => k.Type.Length > 0 && k.MaxSockets >= word.Runes.Count && !k.IsQuest).Select(k => Planned(k, word.Runes.Count))
                    .Where(b => _gear.SlotOf(b) == GearSlot.Shield && Fits(word, b) && _gear.CanWear(player, b, worn.Gives)).Select(b => Made(word, b)).MaxBy(s => _gear.Score(s, player.Class) ?? 0) is { } made)
                shields.Add((word, made));
        }

        _shields = (key, shields);
        return shields;
    }

    private string KeyOf(IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        // (Asked for each of some thousand bases by the same look at them.)
        if (_key is not { } known || !ReferenceEquals(known.Owned, owned) || !ReferenceEquals(known.Worn, worn))
            _key = known = (owned, worn, Written(owned, worn));
        return known.Key;
    }

    private (IReadOnlyDictionary<ItemId, int> Owned, Worn Worn, string Key)? _key;

    private static string Written(IReadOnlyDictionary<ItemId, int> owned, Worn worn) =>
        $"{worn.Player.Class} {worn.Player.Level} {worn.Player.BaseStats.GetValue(StatId.Strength)} {worn.Player.BaseStats.GetValue(StatId.Dexterity)} "
        + $"{worn.Player.GetStat(StatId.StatPoints)} {string.Join(",", worn.Gives.Concat(worn.Hands).Select(i => i.Id.Value))} {string.Join(",", owned.OrderBy(r => r.Key).Select(r => $"{r.Key}{r.Value}"))}";

    // A runeword for a weapon and a shield both (Spirit): what the shield's would take, told once for each Strength the character has.
    private void LogShieldsStrength(Worn worn)
    {
        var strength = worn.Player.BaseStats.GetValue(StatId.Strength) ?? 0;
        foreach (var plan in _wanted.Where(w => !w.ForMercenary && _gear.SlotOf(w.Base) == GearSlot.Weapon))
        {
            var shields = _data.Items.Where(k => k.Type.Length > 0 && k.MaxSockets >= plan.Runeword.Runes.Count && !k.IsQuest).Select(k => Planned(k, plan.Runeword.Runes.Count))
                .Where(b => _gear.SlotOf(b) == GearSlot.Shield && Fits(plan.Runeword, b) && _gear.IsForClass(b, worn.Player.Class)).ToList();
            if (shields.Count == 0 || shields.Exists(b => _gear.CanWear(worn.Player, b, worn.Gives)) || shields.MinBy(b => GearEvaluator.RequiredStrength(b)) is not { } least)
                continue;
            var line = $"{plan.Runeword.Name} in the shield as well as in the weapon would take a {NameOf(least)}: {GearEvaluator.RequiredStrength(least)} Strength and level {least.Info?.RequiredLevel}; the character has {strength} and {worn.Player.Level}.";
            if (line != _strengthTold)
                Log(_logger, _strengthTold = line);
        }
    }
}
