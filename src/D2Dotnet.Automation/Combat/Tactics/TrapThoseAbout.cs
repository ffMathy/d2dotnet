namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A trapper whose target takes nothing from their traps lays them for those about it before anything is done about the target itself: they shoot by themselves meanwhile, and whoever
/// falls to them is blown up beside the target (<see cref="BlowUpTheDead"/>).
/// </summary>
// (Among Bremm Sparkfist's guard, immune to lightning, with four Blood Lords about: stepped off the guards' own lightning, walked and stepped back for 7 s, not one trap laid, and out of the
// game at 27 %. The one corpse there, blown up, had taken 14 and 21 % off two of the guards, where a Fire Blast takes 1 %; run4461 21:27:14-21:27:21, 29 December 2026.)
public sealed class TrapThoseAbout : IFightTactic
{
    private readonly LayTraps _traps;

    /// <summary>Lays them through <paramref name="traps"/>.</summary>
    public TrapThoseAbout(LayTraps traps)
    {
        ArgumentNullException.ThrowIfNull(traps);
        _traps = traps;
    }

    /// <inheritdoc/>
    /// <remarks>Before the first of what is done about the target itself (<see cref="AvoidRetaliation"/>).</remarks>
    public int Order => 790;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _traps.ForOthersAsync(context, cancellationToken);
    }
}
