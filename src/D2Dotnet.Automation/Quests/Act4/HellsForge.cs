using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act4;

// Stage 57 of docs/architecture.md: the SampleBot's HellForgeQuest (QuestsAct4.cs) moved verbatim onto QuestActivity: the
// bot's calls became the ILegacyQuestSteps seam's (Boss.Fight its FightBoss, the walk's fight on the way its WalkTo's), Bot.Log the
// quest's logger, Stuck a NavigationStuckException, Clock.Sleep the services' clock with the same name, the quest items its
// QuestItems, IsDone (Act3.GoalMet) QuestActivity's default. Act3.WearInHand and WearOldWeapon round the strikes are
// QuestSteps.Wield and PutBackWeapon (the EquipmentService of stage 53, which calls them, the old weapon kept on disk too):
// as before, the hammer is put back after the strikes whatever they did, and a throw before that leaves it worn for the
// town's chore.

/// <summary>
/// Hell's Forge: Mephisto's Soulstone from Cain, Hephasto the Armorer killed at the Hellforge in the River of Flame for
/// his Hellforge Hammer, the stone set on the forge and smashed with the hammer in hand (gems fall, picked up), then
/// Cain told.
/// </summary>
public sealed class HellsForge(QuestServices services) : QuestActivity(services)
{
    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act4HellForge;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain4];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.MephistosSoulstone, ItemId.HellforgeHammer];

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async IAsyncEnumerable<RoutineMark> Steps(QuestContext q, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (!bot.HasItem(ItemId.MephistosSoulstone))
        {
            q.Log("Hell's Forge: Mephisto's Soulstone from Cain.");
            await foreach (var mark in bot.Travel(bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // (None from him: it lies on the forge already, after a trip to town in this game; seen to there.)
            await foreach (var mark in bot.TalkTo(MonsterId.DeckardCain4, new StrongBox<bool>(), 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        q.Log("Hell's Forge: to the Hellforge in the River of Flame.");
        await foreach (var mark in bot.Travel(AreaId.RiverOfFlame)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var forge = bot.PresetPosition(ObjectId.HellForge) ?? throw new NavigationStuckException("The River of Flame has no Hellforge.");
        await foreach (var mark in bot.Walk(forge, arriveWithin: 8)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;

        bool StoneIsSet() => bot.ReadObjects().Any(o => o.Class == ObjectId.HellForge && o.Mode == Opened);
        if (!bot.HasItem(ItemId.MephistosSoulstone) && !StoneIsSet())
            throw new NavigationStuckException("Cain gave no Mephisto's Soulstone.");

        // Hephasto guards the forge; his hammer falls with him.
        for (var round = 0; round < 4 && !bot.HasItem(ItemId.HellforgeHammer); round++)
        {
            await foreach (var mark in BossFights.Of(bot.Bosses, m => m.IsEnemy && m.Class == MonsterId.Hephasto, "Hephasto", new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.FightNearby(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in bot.PickUp(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!bot.HasItem(ItemId.HellforgeHammer))
            throw new NavigationStuckException("No Hellforge Hammer after Hephasto.");
        bot.Proof("got the Hellforge Hammer");

        // The stone onto the forge (a click with it carried), then the forge struck with the hammer in hand.
        await foreach (var mark in bot.Walk(forge, arriveWithin: 6)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in bot.FightNearby(20)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (bot.HasItem(ItemId.MephistosSoulstone) && !StoneIsSet())
            await foreach (var mark in bot.UseObject(ObjectId.HellForge, new StrongBox<bool>(), until: () => !bot.HasItem(ItemId.MephistosSoulstone))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        var reward = new OwedDrop("the Hellforge", AreaId.RiverOfFlame, forge);
        IReadOnlySet<UnitId> lying = new HashSet<UnitId>();
        await foreach (var mark in (q.Steps
            // (Act3.WearInHand: the old weapon remembered, here on disk too.)
            .Wield(ItemId.HellforgeHammer)
            .Do(async _ =>
            {
                // (The forge takes blows only once the stone is set: opened, not while it opens. Then three, as the orb takes two.)
                await Services.Clock.OpenedAsync(bot.ReadObjects, o => o.Class == ObjectId.HellForge, Opens, "HellForgeQuest.Opens", cancellationToken).ConfigureAwait(false);
                await ReadyForTheRewardAsync(cancellationToken).ConfigureAwait(false);
                lying = RunesLying(forge);
                try
                {
                    await bot.StrikeObjectAsync(ObjectId.HellForge, () => IsDone(q.Context), cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    // (Smashed, its reward is on the way whatever comes between: gone back for in this game.)
                    if (IsDone(q.Context))
                        bot.Acts.Owed.Owe(reward);
                }
            })
            // (Act3.WearOldWeapon.)
            .PutBackWeapon()
            .Run())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;

        bot.Proof(IsDone(q.Context) ? "the soulstone smashed" : "the soulstone not smashed");
        if (!IsDone(q.Context))
            throw new NavigationStuckException("The Hellforge did not take the strike.");
        q.Log("Hell's Forge: the soulstone is smashed.");

        // The reward, once a difficulty: a rune and four gems, thrown out by the forge only when the stone's souls have
        // risen, seconds after the quest log says it is done. (Nightmare's was left lying: she was off 2 s after the strike.)
        // (Fought meanwhile: she stood still in the pack round the forge until it fell. A rune that lay there before is not it.)
        var smashed = Services.Clock.Time.GetUtcNow();
        bool RewardLies() => RunesLying(forge).Any(r => !lying.Contains(r));
        while (!RewardLies() && Services.Clock.Time.GetUtcNow() - smashed < RewardWait)
        {
            if (Services.Enemies(bot.Player().Position, Clear).Any())
                await foreach (var mark in bot.FightNearby(Clear)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            // (A look between fights, ended the moment the reward lies.)
            await Services.Clock.UntilAsync(RewardLies, TimeSpan.FromMilliseconds(50), "HellForgeQuest.Reward", cancellationToken).ConfigureAwait(false);
        }

        if (RewardLies())
            q.Log($"Hell's Forge: the forge gave its rune after {(Services.Clock.Time.GetUtcNow() - smashed).TotalSeconds:0.0} s.");
        else
            q.Log($"Hell's Forge: no rune from the forge in {RewardWait.TotalSeconds:0} s.");
        await bot.BossLoot.TakeAsync(reward, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the forge's reward");
    }

    // Before the blow that smashes it, what could take her from the reward or leave it lying: the monsters about, little
    // life or mana, no room for a rune and four gems.
    private async Task ReadyForTheRewardAsync(CancellationToken cancellationToken)
    {
        var bot = Services;
        for (var round = 0; round < 4 && bot.Enemies(bot.Player().Position, Clear).Any(); round++)
            await bot.FightNearbyAsync(Clear, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.Player().LifePercent is { } life && life < LifeWanted)
            throw new NeedTownException($"life at {life}% before the Hellforge is smashed: healed first, for its reward");
        await bot.TopUpManaAsync(50, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.Acts.Room is { } room)
            await room.MakeRoomForAsync(4, 2, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private const int Clear = 30, LifeWanted = 60;

    // The forge's mode once the stone lies on it (objects.txt's modes: 0 neutral, 1 operating, 2 opened, 3 to 7 its own).
    private const uint Opened = 2;

    private static readonly TimeSpan Opens = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RewardWait = TimeSpan.FromSeconds(20);

    private HashSet<UnitId> RunesLying(Point forge) =>
        Services.ReadItems().Where(i => i.Location == ItemLocation.Ground && RunewordCatalog.IsRune(i) && i.Position.DistanceTo(forge) <= 30).Select(i => i.Id).ToHashSet();
}
