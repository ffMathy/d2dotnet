namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the second rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim; the step out is
// the HazardService's (stage 34).

/// <summary>Standing in fire (a fire wall, burning ground): out of it before anything else, up to 30 times a fight.</summary>
public sealed class FireStep : IFightTactic
{
    private readonly HazardService _hazards;

    /// <summary>Steps out of the fire <paramref name="hazards"/> sees.</summary>
    public FireStep(HazardService hazards)
    {
        ArgumentNullException.ThrowIfNull(hazards);
        _hazards = hazards;
    }

    /// <inheritdoc/>
    public int Order => 200;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        if (session.FireSteps < 30 && (await _hazards.StepOutOfFireAsync(context.Player, cancellationToken: cancellationToken).ConfigureAwait(false)))
        {
            session.FireSteps++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
