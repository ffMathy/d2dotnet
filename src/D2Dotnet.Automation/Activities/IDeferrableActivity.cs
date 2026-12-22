namespace D2Dotnet.Automation.Activities;

/// <summary>
/// An activity the game does without as well (a farm run for something worth having): when it asks for more levels than the character
/// has, it is put off for a while and the game goes on, instead of levelling for it.
/// </summary>
/// <remarks>
/// (The Countess in Hell, 16 December 2026: driven out six times at level 78 by their guards, the runs asked for level 79 first,
/// and an hour of levelling in Act 1, where little gives experience at 78, gained none of it while Act 1's quests waited.)
/// The default is <see cref="Farming.BossRun"/>: a farm run asked of the selector is put off once its level is out of reach.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IDeferrableActivity"/></example>
public interface IDeferrableActivity : IActivity
{
    /// <summary>Puts it off: it is not chosen again for a while.</summary>
    /// <param name="why">Why, in a player's words, for the log.</param>
    void PutOff(string why);
}
