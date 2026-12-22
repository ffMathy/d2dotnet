using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the first rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its comment;
// the dodge itself is the HazardService's (stage 34).

/// <summary>Lightning coming at them: out of its way first, up to 40 times a fight.</summary>
public sealed class LightningDodge : IFightTactic
{
    private readonly HazardService _hazards;

    /// <summary>Dodges the lightning <paramref name="hazards"/> sees.</summary>
    public LightningDodge(HazardService hazards)
    {
        ArgumentNullException.ThrowIfNull(hazards);
        _hazards = hazards;
    }

    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var monster = context.Target;
        // Standing in fire (a fire wall, burning ground): out of it before anything else, a few times a fight.
        // Lightning coming at them: out of its way first (it hits very hard: Diablo's beam, Storm Casters).
        if (session.LightningDodges < 40 && (await _hazards.DodgeLightningAsync(context.Player, monster.Type is MonsterType.Unique or MonsterType.SuperUnique ? monster : null, cancellationToken: cancellationToken).ConfigureAwait(false)))
        {
            session.LightningDodges++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
