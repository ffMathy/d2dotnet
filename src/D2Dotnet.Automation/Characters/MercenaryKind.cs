namespace D2Dotnet.Automation.Characters;

// Stage 40 of the architecture's migration: moved verbatim from Town/MercenaryService.cs, so the profile's MercenaryPlan (a
// cross-cutting record, which may use nothing above L1) can name the kind.

/// <summary>The kind of mercenary a class takes, kept all game long.</summary>
public enum MercenaryKind
{
    /// <summary>Act 2 Defensive: Defiance in Normal and Hell, Holy Freeze in Nightmare.</summary>
    Act2Defensive,

    /// <summary>Act 2 Offensive: Blessed Aim in Normal and Hell, Might in Nightmare.</summary>
    Act2Offensive,

    // (Stage 46 of the architecture's migration: the War Cry Barbarian's mercenary, as Maxroll's Barbarian leveling guide has it.)

    /// <summary>
    /// Act 1 Fire: a Rogue from Kashya's list who shoots Fire Arrow (not Cold Arrow), whose fire hurts what their physical
    /// attacks do not.
    /// </summary>
    Act1Fire,
}
