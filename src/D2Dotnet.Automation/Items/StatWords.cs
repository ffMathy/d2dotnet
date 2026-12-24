using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>An item's stats in the log's words.</summary>
internal static class StatWords
{
    /// <summary>The stats, each with what it is of when it has one: "MaxLife=10, SingleSkill[FireBolt]=3".</summary>
    /// <param name="stats">The stats.</param>
    public static string Of(IEnumerable<Stat> stats) =>
        string.Join(", ", stats.Select(s => s.Layer == 0 ? $"{s.Id}={s.Value}"
            : s.Id is StatId.SingleSkill or StatId.NonClassSkill ? $"{s.Id}[{(SkillId)s.Layer}]={s.Value}" : $"{s.Id}[{s.Layer}]={s.Value}"));

    /// <summary>What an identified item gives: its stats without its wear and its number.</summary>
    /// <param name="item">The item.</param>
    public static string Bonuses(Item item) =>
        Of(item.Stats.Where(s => s.Id is not (StatId.Durability or StatId.MaxDurability or StatId.Quantity)));
}
