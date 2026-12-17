using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 55 of docs/architecture.md: the SampleBot's FetchQuestItem (QuestsAct2.cs) on the quest shapes of stage 53: its
// run (the item kept, to the area, walked up to where the level places the container within 8, fought round within 25,
// "at the <container>", clicked until the item drops, half a second, a fight within 15, the pick-up, stopped when it is not
// carried) is QuestSteps.Travel then FetchFrom, which does those steps in that order with those reaches (the pick-up within
// 15, the bot's default reach, which await PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false) was). Its lines are FetchFrom's ("<quest>: the <item> from the
// <container> in <area>.", written on arrival rather than before the travel; "<quest>: got the <item>."), its failures
// NavigationStuckExceptions (the old Stuck). Each fetch says when it is done itself, as the old list's lambdas did.
// Stage 56: a fetch may say how FetchFrom reaches its container (Khalim's chests, placed as any of three classes).

/// <summary>
/// A quest item from a container at the end of a level (the Horadric Cube's chest, the Staff of Kings' chest, the Tainted
/// Sun altar): travel there, walk up to where the level places the container, fight what guards it, click it and pick up
/// what it drops.
/// </summary>
public abstract class FetchQuest : QuestActivity
{
    private readonly AreaId _area;
    private readonly ObjectId _container;
    private readonly ItemId _item;
    private readonly FetchOptions? _options;

    /// <summary><paramref name="item"/> fetched for <paramref name="quest"/> from <paramref name="container"/> in <paramref name="area"/>.</summary>
    /// <remarks>FetchFrom reaches the container as <paramref name="options"/> say (its defaults when null).</remarks>
    protected FetchQuest(QuestServices services, QuestId quest, AreaId area, ObjectId container, ItemId item, FetchOptions? options = null)
        : base(services) =>
        (Quest, _area, _container, _item, _options) = (quest, area, container, item, options);

    /// <inheritdoc/>
    public override QuestId Quest { get; }

    /// <summary>The item fetched.</summary>
    public ItemId Item => _item;

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [_item];

    /// <summary>True once the item is no longer wanted (carried, or used).</summary>
    public abstract override bool IsDone(ActivityContext context);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        await foreach (var mark in q.Steps.Travel(_area).FetchFrom(_container, _item, _options).Run()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }
}
