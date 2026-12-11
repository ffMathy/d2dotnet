using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the death and the corpse (Survival.DeathRecovery and
// CorpseRecovery) moved at stage 26, before the corpse's pickup (Bot.PickUpCorpse: a walk and a click, stages 30 and 33),
// the town and the heartbeat's player read (Bot.Town, Bot.Player), the healer (Bot.HealInTown, stage 37) and the
// diagnostics (Bot.Failure, Screenshot, Surroundings). (The wait for an area went at stage 31: the
// Navigation.IAreaTransitionWaiter's.) The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the death and the corpse still borrow from the SampleBot's bot.</summary>
public interface ILegacyDeath
{
    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>Picks up her corpse when one lies near (in town after a new game).</summary>
    Task PickUpCorpseAsync(CancellationToken cancellationToken = default);

    /// <summary>Heals in town when her life is below <paramref name="below"/> percent.</summary>
    Task HealInTownAsync(int below, CancellationToken cancellationToken = default);

    /// <summary>Logs a failure with a screenshot of it.</summary>
    void Failure(string message);

    /// <summary>A screenshot named for <paramref name="reason"/>.</summary>
    void Screenshot(string reason);

    /// <summary>What is round <paramref name="at"/>, in words, for the log.</summary>
    string Surroundings(Point at);
}
