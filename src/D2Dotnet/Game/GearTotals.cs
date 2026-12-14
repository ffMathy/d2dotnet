namespace D2Dotnet.Game;

/// <summary>
/// What gear gives that counts only over the whole outfit: the resistances (up to their cap) and the rates that work in
/// steps (<see cref="Breakpoints"/>). Added up over the items, then weighed once (<see cref="GearValue.Whole"/>).
/// </summary>
/// <param name="Fire">Fire resistance, percent.</param>
/// <param name="Cold">Cold resistance, percent.</param>
/// <param name="Lightning">Lightning resistance, percent.</param>
/// <param name="Poison">Poison resistance, percent.</param>
/// <param name="Cast">Faster cast rate, percent.</param>
/// <param name="HitRecovery">Faster hit recovery, percent.</param>
/// <param name="Block">Faster block rate, percent.</param>
/// <param name="Attack">Increased attack speed, percent.</param>
/// <param name="Defense">Defence, the bases' and their bonuses', in points.</param>
public readonly record struct GearTotals(int Fire, int Cold, int Lightning, int Poison, int Cast, int HitRecovery, int Block, int Attack, int Defense = 0)
{
    /// <summary>What the item gives.</summary>
    public static GearTotals Of(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        int Stat(StatId id) => item.GetStat(id) ?? 0;
        return new GearTotals(Stat(StatId.FireResist), Stat(StatId.ColdResist), Stat(StatId.LightningResist), Stat(StatId.PoisonResist),
            Stat(StatId.FasterCastRate), Stat(StatId.FasterHitRecovery), Stat(StatId.FasterBlockRate), Stat(StatId.IncreasedAttackSpeed), Stat(StatId.Defense));
    }

    /// <summary>The two together.</summary>
    public static GearTotals operator +(GearTotals a, GearTotals b) => new(a.Fire + b.Fire, a.Cold + b.Cold, a.Lightning + b.Lightning,
        a.Poison + b.Poison, a.Cast + b.Cast, a.HitRecovery + b.HitRecovery, a.Block + b.Block, a.Attack + b.Attack, a.Defense + b.Defense);

    /// <summary>The two together.</summary>
    public static GearTotals Add(GearTotals a, GearTotals b) => a + b;

    /// <summary>The most of each of the two.</summary>
    public static GearTotals Most(GearTotals a, GearTotals b) => new(Math.Max(a.Fire, b.Fire), Math.Max(a.Cold, b.Cold), Math.Max(a.Lightning, b.Lightning),
        Math.Max(a.Poison, b.Poison), Math.Max(a.Cast, b.Cast), Math.Max(a.HitRecovery, b.HitRecovery), Math.Max(a.Block, b.Block),
        Math.Max(a.Attack, b.Attack), Math.Max(a.Defense, b.Defense));

    /// <summary>True when none of it is less than <paramref name="other"/>'s.</summary>
    public bool Covers(GearTotals other) => Most(this, other) == this;
}
