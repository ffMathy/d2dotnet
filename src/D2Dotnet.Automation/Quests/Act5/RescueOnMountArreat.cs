using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's RescueOnMountArreatQuest (QuestsAct5.cs) moved verbatim onto
// QuestActivity: the bot's calls became the seams' (bot.Act[area]'s presets ILegacyActQuests.PresetPositions, the cage's click by
// its unit UseObjectUnit, the quest log's picture ProofQuestLog), Bot.Log the quest's logger, IsDone (Act3.GoalMet)
// QuestActivity's default.

/// <summary>
/// Rescue on Mount Arreat: the fifteen barbarians caged in the Frigid Highlands freed. Each cage (the level places them)
/// is gone to, its guards fought, and its door broken; then Qual-Kehk is told. (Exploring the level killed the guards but
/// opened no cage.)
/// </summary>
public sealed class RescueOnMountArreat : QuestActivity
{
    // How far from the middle of a cage its door may stand (the cages of the Frigid Highlands are some 16 across).
    private const int DoorWithin = 16;

    // How often one cage is gone to before the character goes to Qual-Kehk with it shut.
    private const int TriesEach = 3;

    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public RescueOnMountArreat(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act5RescueOnMountArreat;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.QualKehk];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        await bot.TravelAsync(AreaId.FrigidHighlands, cancellationToken).ConfigureAwait(false);
        var cages = Services.PresetPositions(AreaId.FrigidHighlands, ObjectId.CagedWussie).ToList();
        q.Log($"Rescue on Mount Arreat: {cages.Count} cages in the Frigid Highlands.");
        var opened = 0;
        var tried = new Dictionary<Point, int>();
        while (cages.Count > 0 && !IsDone(q.Context))
        {
            var here = bot.Player().Position;
            var cage = cages.MinBy(c => tried.GetValueOrDefault(c) * 10_000 + here.DistanceTo(c));
            cages.Remove(cage);
            q.Log($"Rescue on Mount Arreat: to the cage at {cage} ({cages.Count} left after it).");
            await bot.GoToAsync(cage, arriveWithin: 8, "a cage of the Barbarians", cancellationToken: cancellationToken).ConfigureAwait(false);
            // Its guards first: a cage opened among them is a fight with them back to the bars. The cage's door is a monster (monstats.txt's
            // prisondoor), and breaking it frees the Barbarians: the fight broke it with the guards, or it is broken now. (The Barbarians
            // themselves, the object CagedWussie, were clicked: it never did anything, 25 clicks and half a minute at three cages, run3883
            // 23:40:59-23:44:03, 22 December 2026.)
            await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
            Monster? Door() => bot.ReadMonsters().Where(m => m.Class == MonsterId.PrisonDoor && m.IsEnemy && m.Position.DistanceTo(cage) <= DoorWithin)
                .MinBy(m => m.Position.DistanceTo(cage));
            if (Door() is { } door)
                await bot.Bus.InvokeAsync(new Combat.FightMonster(door.Id, Seconds: 20), cancellationToken).ConfigureAwait(false);
            if (Door() is not null)
            {
                // (Again after the others, come to from another side: the second of three stood at 17 % of its life with no shot at it, and all of Qual-Kehk's
                // town and the way to the first two cages came before it was gone back to, a minute; run4247 11:35:16-11:36:31, 27 December 2026.)
                var again = tried[cage] = tried.GetValueOrDefault(cage) + 1;
                bot.Failure($"The door of the cage at {cage} still stands{(again < TriesEach ? ": tried again after the others" : "")}.");
                if (again < TriesEach)
                    cages.Add(cage);
                continue;
            }

            opened++;
            bot.Proof($"cage {opened} opened");
        }

        q.Log($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.");
        await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        await bot.Rewards.TalkAsync(MonsterId.QualKehk, cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.ProofQuestLogAsync($"{Quest} ({q.Status})", cancellationToken).ConfigureAwait(false);
    }
}
