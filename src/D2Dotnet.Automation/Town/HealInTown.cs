using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Town;

// Moved verbatim from the SampleBot's Bot.HealInTownAsync (Bot.Survival.cs) at stage 69 (step 5) of the architecture's migration,
// with its comments. Its table, Bot.Healers (Bot.Tables.cs, a forwarder to the facts' TownNpcs since stage 9), is
// TownNpcs.Of(town).Healer. A command since 18 December 2026: the TownHealer class and its ITownHealer role, which only sent
// it, are gone (.claude/rules/actions-as-commands.md); what it asked of the bot is the handler's parameters.

/// <summary>
/// Being healed in town: talked to the town's healer when their life or mana is below <see cref="Below"/> percent, a curse is on them that multiplies the damage
/// they take, or their mercenary's life so low that a potion would be given to them out of town: the healer heals both. Sent
/// through Wolverine's <c>IMessageBus</c>: <c>await bus.InvokeAsync(new HealInTown(90), cancellationToken)</c>.
/// </summary>
/// <param name="Below">The life or mana (percent) below which the character is healed.</param>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="HealInTown"/></example>
public sealed record HealInTown(int Below = 90) : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => "being healed";

    /// <inheritdoc/>
    // (A walk across a town and a talk: the longest town, Lut Gholein, some 8 s.)
    public TimeSpan Budget => TimeSpan.FromSeconds(10);
}

/// <summary>Runs <see cref="HealInTown"/>: talking to the town's healer heals.</summary>
public static partial class HealInTownHandler
{
    /// <summary>Talks to their town's healer when their life or mana is below the command's mark, or the mercenary is badly hurt.</summary>
    /// <param name="command">The command.</param>
    /// <param name="character">Them, read anew.</param>
    /// <param name="reader">The mercenary's life.</param>
    /// <param name="npcs">The walk up to the healer and the talk.</param>
    /// <param name="proof">Where a failure is logged with a picture.</param>
    /// <param name="logger">Where its lines go.</param>
    /// <param name="cancellationToken">Ends the walk and the talk early.</param>
    public static async Task Handle(HealInTown command, HeartbeatPlayer character, GameReader reader, INpcTalk npcs, ProofTrail proof, ILogger<HealInTown> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(npcs);
        ArgumentNullException.ThrowIfNull(proof);
        var player = character.Player();
        int? Mercenary() => reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.LifePercent;
        var mercenary = Mercenary();
        // (The healer of each act's town: talking to them heals; Bot.Healers.)
        if (TownNpcs.Of(player.Area) is not { Healer: var healer } || !(Cursed(player) || Wanted(command.Below, player.LifePercent, player.ManaPercent, mercenary)))
            return;
        if (await npcs.TalkToAsync(healer, speech: 0, cancellationToken).ConfigureAwait(false))
            Log(logger, $"Talked to {healer}: life {character.Player().LifePercent}%, mana {character.Player().ManaPercent}%{(mercenary > 0 ? $", the mercenary {mercenary}% before and {Mercenary()}% after" : "")}{(!Cursed(player) ? "" : Cursed(character.Player()) ? ", still cursed" : ", the curse lifted")}.");
        else
            proof.Failure($"Could not talk to {healer}; going on with life {character.Player().LifePercent}%.");
    }

    // (A curse that multiplies what the character takes is lifted by the healer too.)
    internal static bool Cursed(MainPlayer player) => player.States.Any(Survival.DefaultSurvivalPolicy.DangerousCurses.Contains);

    // (Out of the town with the mercenary at 15 %, three of the four healing potions just bought went to them in 5 s, and the character was in town for more 12 s later, three
    // trips in 90 s; run4337 11:02:48-11:04:18, 28 December 2026. That a town's healers heal the
    // hireling too: the Lord of Destruction guide's page on hirelings, classic.hiveworkshop.com/diablo2exp/basics/hirelings.shtml.)
    internal static bool Wanted(int below, int? life, int? mana, int? mercenary) => !(life >= below && mana >= below) || mercenary is > 0 and < Survival.MercenaryTender.HealBelow;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
