namespace D2Dotnet.Automation.Combat;

// Stage 35 of docs/architecture.md: the second rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim; the step out is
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
    public TacticResult Try(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        if (session.FireSteps < 30 && _hazards.StepOutOfFire(context.Player))
        {
            session.FireSteps++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
