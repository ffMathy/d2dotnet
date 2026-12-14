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
    public override QuestId Quest => QuestId.Act4HellForge;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.DeckardCain4];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.MephistosSoulstone, ItemId.HellforgeHammer];

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (!bot.HasItem(ItemId.MephistosSoulstone))
        {
            q.Log("Hell's Forge: Mephisto's Soulstone from Cain.");
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.TalkToAsync(MonsterId.DeckardCain4, speech: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!bot.HasItem(ItemId.MephistosSoulstone))
                throw new NavigationStuckException("Cain gave no Mephisto's Soulstone.");
        }

        q.Log("Hell's Forge: to the Hellforge in the River of Flame.");
        await bot.TravelToAsync(AreaId.RiverOfFlame, cancellationToken: cancellationToken).ConfigureAwait(false);
        var forge = bot.PresetPosition(ObjectId.HellForge) ?? throw new NavigationStuckException("The River of Flame has no Hellforge.");
        await bot.WalkToAsync(forge, arriveWithin: 8, cancellationToken: cancellationToken).ConfigureAwait(false);

        // Hephasto guards the forge; his hammer falls with him.
        for (var round = 0; round < 4 && !bot.HasItem(ItemId.HellforgeHammer); round++)
        {
            await bot.FightBossAsync(m => m.IsEnemy && m.Class == MonsterId.Hephasto, "Hephasto", cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.FightNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            await bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!bot.HasItem(ItemId.HellforgeHammer))
            throw new NavigationStuckException("No Hellforge Hammer after Hephasto.");
        bot.Proof("got the Hellforge Hammer");

        // The stone onto the forge (a click with it carried), then the forge struck with the hammer in hand.
        await bot.WalkToAsync(forge, arriveWithin: 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (bot.HasItem(ItemId.MephistosSoulstone))
            await bot.UseObjectAsync(ObjectId.HellForge, until: () => !bot.HasItem(ItemId.MephistosSoulstone), cancellationToken: cancellationToken).ConfigureAwait(false);
        await q.Steps
            // (Act3.WearInHand: the old weapon remembered, here on disk too.)
            .Wield(ItemId.HellforgeHammer)
            .Do(async _ =>
            {
                // (The forge takes blows only once the stone is set: opened, not while it opens. Then three, as the orb takes two.)
                var set = Services.Clock.Time.GetUtcNow();
                while (bot.ReadObjects().Any(o => o.Class == ObjectId.HellForge && o.Mode != Opened) && Services.Clock.Time.GetUtcNow() - set < Opens)
                    await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(50), "HellForgeQuest.Opens", cancellationToken).ConfigureAwait(false);
                await bot.StrikeObjectAsync(ObjectId.HellForge, () => IsDone(q.Context), cancellationToken).ConfigureAwait(false);
            })
            // (Act3.WearOldWeapon.)
            .PutBackWeapon()
            .RunAsync(cancellationToken).ConfigureAwait(false);

        bot.Proof(IsDone(q.Context) ? "the soulstone smashed" : "the soulstone not smashed");
        if (!IsDone(q.Context))
            throw new NavigationStuckException("The Hellforge did not take the strike.");
        q.Log("Hell's Forge: the soulstone is smashed.");

        // The reward, once a difficulty: a rune and four gems, thrown out by the forge only when the stone's souls have
        // risen, seconds after the quest log says it is done. (Nightmare's was left lying: she was off 2 s after the strike.)
        var smashed = Services.Clock.Time.GetUtcNow();
        while (!RewardLies(forge) && Services.Clock.Time.GetUtcNow() - smashed < RewardWait)
            await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(50), "HellForgeQuest.Reward", cancellationToken).ConfigureAwait(false);
        if (RewardLies(forge))
            q.Log($"Hell's Forge: the forge gave its rune after {(Services.Clock.Time.GetUtcNow() - smashed).TotalSeconds:0.0} s.");
        else
            q.Log($"Hell's Forge: no rune from the forge in {RewardWait.TotalSeconds:0} s.");
        await bot.FightNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        await bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        bot.Proof("the forge's reward");
    }

    // The forge's mode once the stone lies on it (objects.txt's modes: 0 neutral, 1 operating, 2 opened, 3 to 7 its own).
    private const uint Opened = 2;

    private static readonly TimeSpan Opens = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RewardWait = TimeSpan.FromSeconds(20);

    private bool RewardLies(Point forge) =>
        Services.ReadItems().Any(i => i.Location == ItemLocation.Ground && RunewordCatalog.IsRune(i) && i.Position.DistanceTo(forge) <= 30);
}
