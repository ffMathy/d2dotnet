using D2Dotnet.Automation.Steps.Routines;
namespace D2Dotnet.Automation.Town;

// Stage 69 (step 7) of the architecture's migration: the healing the retreat and the death asked of the SampleBot's bot through
// ILegacyRetreat and ILegacyDeath (Bot.HealInTownAsync, the TownHealer's since step 5). A role, so they take the healer
// late (Lazy: it talks to an NPC, whose walk and travel come back to them) and their tests a fake of it.

/// <summary>Heals her in town.</summary>
/// <remarks>
/// Default <see cref="TownHealer"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownHealer"/></example>
public interface ITownHealer
{
    /// <summary>In town, talks to the healer when life or mana is below <paramref name="below"/> percent.</summary>
    /// <param name="below">The life or mana (percent) below which she is healed (90).</param>
    /// <param name="cancellationToken">Ends the walk and the talk early.</param>
    Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="ITownHealer"/> whose healing is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="ITownHealer"/> shipped, so the routine is this interface's (the <see cref="TownHealer"/> is one). The
/// preparation and the retreat nest it through <see cref="TownHeals.Of"/>: the walk to the healer and the talk show under
/// them.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownHealerSteps"/></example>
public interface ITownHealerSteps : ITownHealer
{
    /// <summary><see cref="ITownHealer.HealInTownAsync"/> as a routine.</summary>
    /// <param name="below">The life or mana (percent) below which she is healed (90).</param>
    Routine Heal(int below = 90);
}

/// <summary>Healing in town as a routine, of any <see cref="ITownHealer"/>.</summary>
public static class TownHeals
{
    /// <summary>The healing: <paramref name="healer"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="healer">Who heals her.</param>
    /// <param name="below">The life or mana (percent) below which she is healed (90).</param>
    public static Routine Of(ITownHealer healer, int below = 90)
    {
        ArgumentNullException.ThrowIfNull(healer);
        return healer is ITownHealerSteps steps
            ? steps.Heal(below)
            : Routines.Do("", cancellationToken => healer.HealInTownAsync(below, cancellationToken));
    }
}
