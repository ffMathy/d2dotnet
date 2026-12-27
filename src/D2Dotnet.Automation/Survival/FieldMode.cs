using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// Stage 69 (step 5) of the architecture's migration: the field's mode, which the SampleBot kept on its Bot (NoPotions, set by the
// goal runner for a funds activity and by the gold farm run, Farming.FarmingMode) and on its funds requests (Funds.Farming, which
// Bot.RepairsAffordable read). The farming flag lives here, in L3, because the town's RepairService (L3) reads it and the
// FundsRequests (Farming, L4) cannot be read from below: the FundsRequests sets it as its own Farming changes.

/// <summary>
/// What the field is played for now: gold farming drinks and buys no potion, and the repairs wait for the round's gold.
/// </summary>
public sealed class FieldMode
{
    /// <summary>
    /// Gold farming: no potion bought or drunk (they cost what the farming earns). Low life or mana sends them to town by
    /// portal instead (healed there for nothing); close to dying with monsters about, out of the game.
    /// </summary>
    public bool NoPotions { get; set; }

    /// <summary>
    /// True while a level is explored for the monsters in it (levelling), not to find something or to get through: they are
    /// fought before the next hop, and the mana is for them.
    /// </summary>
    public bool Clearing { get; set; }

    /// <summary>
    /// What a monster has to be worth stopping for, while a level is gone through for some of them alone: for gold the
    /// champions, uniques and chests (<c>Engagement.IsPrize</c>), for experience those that still give it
    /// (<c>Engagement.WorthExperience</c>). All others are passed by unless they are a danger to them. Null: no such choice.
    /// It comes before <see cref="Clearing"/>.
    /// </summary>
    public Func<Monster, bool>? OnlyWorth { get; set; }

    /// <summary>
    /// True while the character is after the experience of some monsters alone, or goes the way of a quest begun before and not done: only the
    /// sparkling chests are opened on the way.
    /// </summary>
    // (A plain one takes 1.2 s, and 450 of 14 December 2026 gave nothing a time in three and else gold, potions and arrows for
    // the most part: less than the 2,400 experience of those 1.2 s, at 120,000 a minute, is worth to them.)
    public bool LeavesPlainChests { get; set; }

    /// <summary>
    /// True while something is looked for in a level that is not its monsters (a boss, a quest's object): they are passed by
    /// unless they are a danger to them.
    /// </summary>
    public bool Searching { get; set; }

    /// <summary><see cref="Searching"/> until it is disposed, unless the field already says what of its monsters is wanted.</summary>
    internal IDisposable Search()
    {
        var says = Clearing || OnlyWorth is not null || Searching;
        Searching |= !says;
        return new Over(says ? null : this);
    }

    private sealed class Over(FieldMode? field) : IDisposable
    {
        public void Dispose()
        {
            if (field is not null)
                field.Searching = false;
        }
    }

    /// <summary>
    /// True while a level is crossed for something in it (the seals of the Chaos Sanctuary), <see cref="Clearing"/> for what
    /// stands where a trip ends: on the way, with the mana to hop on, a pack where a hop lands is gone round when there is a way, and nothing is
    /// stopped for.
    /// </summary>
    public bool Passing { get; set; }

    /// <summary>True while the character fights what stands about an object or a drop: that alone is wanted, and what none of their skills hurts is left standing.</summary>
    internal bool AtAnObject { get; set; }

    /// <summary>
    /// True while gold is being farmed to a target (the funds requests' Farming, set by them): a repairs trip waits for
    /// the round's end once the smith has not repaired.
    /// </summary>
    public bool Farming { get; set; }
}
