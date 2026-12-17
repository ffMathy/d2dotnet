using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Quests.Act2;

// Stage 55 of docs/architecture.md, a behaviour change of its own: the SampleBot's TransmuteStaffQuest (QuestsAct2.cs) put
// the shaft and the amulet into the cube by hand at fixed cells (the shaft in the first column, the amulet in the last),
// pressed Transmute and took the staff out of the first column. It is now QuestSteps.Transmute with
// CubeRecipes.HoradricStaff: the same trip to town, the same room made for the staff (a free column of four, the kept
// items dropped for it with a full inventory), and the cube service of stage 38 (Town.HoradricCube, as Khalim's Will and the
// rejuvenations use it), which also takes out what was left in the cube before, packs the inputs by size, and takes the
// staff out from where the game put it. The lines are the Transmute step's ("<quest>: StaffOfKings, AmuletOfTheViper into
// the cube.", "The cube made a HoradricStaff (at x,y in it).", "HoradricStaff is made."), the screenshot "HoradricStaff".

/// <summary>
/// The Horadric Staff: the Staff of Kings and the Amulet of the Viper transmuted in the Horadric Cube, in town; the staff
/// ends in the inventory.
/// </summary>
public sealed class HoradricStaff(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 3;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act2TheHoradricStaff;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => StaffProgress.StaffDone(Services);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        await foreach (var mark in q.Steps.Transmute(CubeRecipes.HoradricStaff).Run()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }
}
