namespace D2Dotnet.Automation.Characters;

// Stage 40 of docs/architecture.md: moved verbatim from Town/MercenaryService.cs, so the profile's MercenaryPlan (a
// cross-cutting record, which may use nothing above L1) can name the kind.

/// <summary>The kind of mercenary a class takes, kept all game long.</summary>
public enum MercenaryKind
{
    /// <summary>Act 2 Defensive: Defiance in Normal and Hell, Holy Freeze in Nightmare.</summary>
    Act2Defensive,

    /// <summary>Act 2 Offensive: Blessed Aim in Normal and Hell, Might in Nightmare.</summary>
    Act2Offensive,
}
