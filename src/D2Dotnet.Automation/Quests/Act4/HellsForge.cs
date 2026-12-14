using D2Dotnet.Automation.World;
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
                for (var strike = 0; strike < 4 && !IsDone(q.Context); strike++)
                {
                    await bot.UseObjectAsync(ObjectId.HellForge, until: () => IsDone(q.Context), cancellationToken: cancellationToken).ConfigureAwait(false);
                    await Services.Clock.DelayAsync(TimeSpan.FromMilliseconds(1500), "HellForgeQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            })
            // (Act3.WearOldWeapon.)
            .PutBackWeapon()
            .RunAsync(cancellationToken).ConfigureAwait(false);

        bot.Proof(IsDone(q.Context) ? "the soulstone smashed" : "the soulstone not smashed");
        await bot.PickUpNearbyAsync(20, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!IsDone(q.Context))
            throw new NavigationStuckException("The Hellforge did not take the strike.");
        q.Log("Hell's Forge: the soulstone is smashed.");
    }
}
