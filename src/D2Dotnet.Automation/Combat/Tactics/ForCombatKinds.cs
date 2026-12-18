using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/roles-and-registration.md): section 5.3's IFightTactic.AppliesTo(profile), as a wrapper
// round a tactic rather than a member of each (the tactics of before stay as they were moved): a ranged build's tactics
// (AvoidRetaliation, LineOfSight, Kite, ClearLine) are turned off for a melee and a stationary build. Every built-in
// profile is ranged today, so nothing changes for them.

/// <summary>A tactic asked only for the combat kinds given (her profile's style); for the others it passes.</summary>
public sealed class ForCombatKinds : IFightTacticSteps
{
    private readonly ICharacterProfileProvider _profiles;
    private readonly HashSet<CombatKind> _kinds;

    /// <summary><paramref name="inner"/>, asked only when her profile's kind is one of <paramref name="kinds"/>.</summary>
    /// <param name="inner">The tactic.</param>
    /// <param name="profiles">Her profile (the built-in ones when none is given).</param>
    /// <param name="kinds">The kinds it applies to.</param>
    public ForCombatKinds(IFightTactic inner, ICharacterProfileProvider? profiles, params IEnumerable<CombatKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(kinds);
        (Inner, _profiles, _kinds) = (inner, profiles ?? CharacterProfileProvider.Default, [.. kinds]);
    }

    /// <summary>The kinds a ranged build's tactics apply to: all but a melee and a stationary build.</summary>
    public static IReadOnlyList<CombatKind> RangedKinds { get; } = [CombatKind.Ranged, CombatKind.Summoner, CombatKind.Trapper];

    /// <summary>The tactic asked.</summary>
    public IFightTactic Inner { get; }

    /// <inheritdoc/>
    public int Order => Inner.Order;

    /// <summary>True when the tactic applies to <paramref name="profile"/>.</summary>
    public bool AppliesTo(CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _kinds.Contains(profile.Style.Kind);
    }

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AppliesTo(_profiles.For(context.Player)) ? await Inner.TryAsync(context, cancellationToken).ConfigureAwait(false) : TacticResult.Pass;
    }

    /// <inheritdoc/>
    /// <remarks>The inner tactic's own routine (nested in the fight's round), or nothing for the other kinds.</remarks>
    public Routine Try(FightContext context, StrongBox<TacticResult> result)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AppliesTo(_profiles.For(context.Player)) ? TacticTries.Tried(Inner, context, result) : Routines.Do("", static _ => Task.CompletedTask);
    }
}
