using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>What a survival check does.</summary>
public enum SurvivalAction
{
    /// <summary>Nothing: on with what the character was doing.</summary>
    Continue,

    /// <summary>A rejuvenation potion.</summary>
    DrinkRejuvenation,

    /// <summary>A healing potion.</summary>
    DrinkHealing,

    /// <summary>A mana potion.</summary>
    DrinkMana,

    /// <summary>An antidote.</summary>
    DrinkAntidote,

    /// <summary>A thawing potion.</summary>
    DrinkThawing,

    /// <summary>Out of mana with nothing to drink and no monster within 20: stand while it comes back (up to 25 s).</summary>
    WaitForMana,

    /// <summary>To town through a town portal (the level's progress kept): the SampleBot's <c>NeedTown</c>.</summary>
    Retreat,

    /// <summary>Out of the game at once: the SampleBot's <c>LowLife</c>.</summary>
    LeaveGame,

    /// <summary>A blink to <see cref="SurvivalDecision.Landing"/>, clear of them all, and their potions drunk there: faster than a portal to town.</summary>
    HopAway,

    /// <summary>A stamina potion from the bag.</summary>
    DrinkStamina,
}

/// <summary>The decision of a survival check (<see cref="ISurvivalPolicy"/>).</summary>
/// <param name="Action">What to do.</param>
/// <param name="Reason">
/// Why, as the log says it: the message of a retreat or a leave, what the character loses and needs and why a potion of this strength,
/// what an antidote or a thawing potion is for.
/// </param>
public sealed record SurvivalDecision(SurvivalAction Action, string? Reason = null)
{
    /// <summary>Nothing to do.</summary>
    public static SurvivalDecision Continue { get; } = new(SurvivalAction.Continue);

    /// <summary>
    /// The potion asked for by life and mana (the last part of the check), even when none is there to drink: a healing
    /// or mana potion asked for marks its time (a second one is not asked for while the first works); null before.
    /// </summary>
    public PotionType? Need { get; init; }

    /// <summary>
    /// The belt potion to drink (its column is the key); null for an antidote or a thawing potion from the inventory, or no potion.
    /// </summary>
    public Item? BeltPotion { get; init; }

    /// <summary>
    /// A rejuvenation drunk as a way out (instead of leaving, a boss near, falling fast, no mana potion left): it marks
    /// the time of the last one.
    /// </summary>
    public bool Emergency { get; init; }

    /// <summary>Where a <see cref="SurvivalAction.HopAway"/> goes.</summary>
    public Point? Landing { get; init; }

    /// <summary>A retreat from a fast fall: it marks the time (not twice within a minute).</summary>
    public bool FleeToTown { get; init; }

    /// <summary>A retreat for mana, their life not in danger: they come back to what they left, and what was killed stays dead.</summary>
    public bool ForMana { get; init; }

    /// <summary>The decision in a log line: <c>DrinkHealing (need Healing, belt column 2)</c>, <c>LeaveGame "Life is at..."</c>.</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Need is { } need)
            parts.Add($"need {need}");
        if (BeltPotion is { } potion)
            parts.Add($"belt column {potion.Position.X + 1}");
        else if (Action is SurvivalAction.DrinkHealing or SurvivalAction.DrinkMana or SurvivalAction.DrinkRejuvenation or SurvivalAction.DrinkAntidote or SurvivalAction.DrinkThawing or SurvivalAction.DrinkStamina)
            parts.Add("inventory");
        if (Emergency)
            parts.Add("a way out");
        if (FleeToTown)
            parts.Add("fleeing to town");
        return $"{Action}{(parts.Count > 0 ? $" ({string.Join(", ", parts)})" : "")}{(Reason is null ? "" : $" \"{Reason}\"")}";
    }
}

/// <summary>
/// The survival decision at a check (.claude/rules/roles-and-registration.md): what to drink, and when to leave. Pure: it reads only
/// the context.
/// </summary>
/// <remarks>
/// Default <see cref="DefaultSurvivalPolicy"/>, whose numbers are <see cref="SurvivalOptions"/> (register
/// options of your own to change only those). Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="ISurvivalPolicy"/></example>
public interface ISurvivalPolicy
{
    /// <summary>What to do now.</summary>
    SurvivalDecision Evaluate(SurvivalContext context);
}
