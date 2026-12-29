using System.Runtime.CompilerServices;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What the mercenary's gear casts on them when they are struck: Treachery's Fade at level 15, some 60 to each resistance and less damage taken for five
// minutes. (It counted as nothing, and no Treachery was planned for a guard who died in the field or the Maggot Lair of Hell every few minutes at 30,000 gold
// a time, the runes for it at hand; run4425-4433, 29 December 2026. maxroll.gg/d2/resources/mercenary has it among their armours for its Fade. Not for the
// character, who casts such a spell themselves or keeps out of blows.)
public sealed partial class GearEvaluator
{
    // How often a mercenary, who fights hand to hand, is struck: some once in two seconds among the packs they stand in.
    private const double StruckASecond = 0.5;

    private readonly ConditionalWeakTable<StatList, WeighedWhenStruck> _struck = new();

    private sealed record WeighedWhenStruck(GearNeeds Needs, double Worth);

    /// <summary>What a piece does for the mercenary beyond its stats: its auras, and what it casts on them when they are struck.</summary>
    internal double MercenaryExtra(Item item, GearNeeds needs) => AurasWorth(item) + StruckWorth(item, needs);

    private double StruckWorth(Item item, GearNeeds needs)
    {
        // (Asked thousands of times in a search of outfits: worked out once for each read of an item and each needs.)
        if (_struck.TryGetValue(item.Stats, out var known) && ReferenceEquals(known.Needs, needs))
            return known.Worth;
        var worth = item.Stats.Where(s => s.Id == StatId.SkillOnGetHit).Sum(s => CastWorth((SkillId)(s.Layer >> 6), s.Layer & 63, s.Value, needs));
        _struck.AddOrUpdate(item.Stats, new WeighedWhenStruck(needs, worth));
        return worth;
    }

    // The stats the cast gives, weighed as an item's, for the share of a fight it is on them.
    private double CastWorth(SkillId skill, int level, int percent, GearNeeds needs)
    {
        if (_data.SkillLengths.Of(skill, level, _ => 0) is not { } lasts || _data.SkillGifts.Of(skill, level, _ => 0) is not { Count: > 0 } gifts)
            return 0;
        var casts = percent / 100.0 * StruckASecond * lasts.TotalSeconds;
        return GearValue.Alone(new Item { Id = new UnitId(0xFFFF_FFFD), IsIdentified = true, Stats = new StatList([.. gifts]) }, needs) * casts / (1 + casts);
    }
}
