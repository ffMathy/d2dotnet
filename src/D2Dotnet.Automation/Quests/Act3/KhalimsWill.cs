using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: the SampleBot's Khalim's Will quests (QuestsAct3.cs). KhalimPartQuest is the FetchQuest
// shape (QuestSteps.FetchFrom merges it and Act3.FetchFrom, stage 53): its run (the part kept, to the area, the first of the
// three Khalim chests the level places walked up to within 8, fought round within 25, "at the <chest>", clicked until the
// part drops, half a second, a fight within 15, the pick-up within 15, stopped when it is not carried) is Travel then
// FetchFrom with the chests as the classes it may be placed as. Its lines are FetchFrom's ("Act3KhalimsWill: the
// KhalimsEye from the KhalimChest2 in SpiderCavern.", written on arrival rather than "Khalim's Will: KhalimsEye in
// SpiderCavern." before the travel; "Act3KhalimsWill: got the KhalimsEye."), its failure "SpiderCavern has no
// KhalimChest1." for "SpiderCavern has no Khalim chest.". KhalimsFlailQuest and CompellingOrbQuest moved verbatim (the High
// Council through the CouncilTactic, Act3.WearWill and WearOldWeapon round the orb QuestSteps.Wield and PutBackWeapon, the
// EquipmentService of stage 53 which calls them); Act3.WillMade and OrbSmashed into KhalimsWillProgress.

/// <summary>Where Khalim's Will is: made, carried, or used on the Compelling Orb.</summary>
public static class KhalimsWillProgress
{
    /// <summary>True once Khalim's Will is carried or worn, or the orb is smashed with it.</summary>
    public static bool WillMade(QuestServices bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return bot.HasItem(ItemId.KhalimsWill) || OrbSmashed(bot);
    }

    /// <summary>
    /// True once the Compelling Orb is smashed: the Khalim's Will quest done (its reward granted, or the goal met in the
    /// game it was done in).
    /// </summary>
    public static bool OrbSmashed(QuestServices bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return bot.QuestState(QuestId.Act3KhalimsWill) is var status
               && (status & (QuestStatus.RewardGranted | QuestStatus.PrimaryGoalCompleted)) != 0;
    }
}

/// <summary>
/// A part of Khalim's Will from the chest that holds it (Khalim's Eye in the Spider Cavern, their Brain in the Flayer
/// Dungeon's third level, their Heart in the Kurast Sewers' second level): whichever of the three Khalim chests the level
/// places, walked to, fought round, opened, and what it drops picked up.
/// </summary>
public abstract class KhalimsPart : FetchQuest
{
    // Whichever of the three the level places.
    private static readonly FetchOptions Chests = new() { AlsoPlacedAs = [ObjectId.KhalimChest2, ObjectId.KhalimChest3] };

    /// <summary><paramref name="part"/> from the Khalim chest in <paramref name="area"/>.</summary>
    protected KhalimsPart(QuestServices services, AreaId area, ItemId part)
        : base(services, QuestId.Act3KhalimsWill, area, ObjectId.KhalimChest1, part, Chests)
    {
    }

    /// <inheritdoc/>
    public override bool NeedsNoOther => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Services.HasItem(Item) || KhalimsWillProgress.WillMade(Services);
}

/// <summary>Khalim's Eye from its chest in the Spider Cavern.</summary>
public sealed class FetchKhalimsEye(QuestServices services) : KhalimsPart(services, AreaId.SpiderCavern, ItemId.KhalimsEye)
{
    /// <inheritdoc/>
    public override string Title => "Khalim's Eye";

    /// <inheritdoc/>
    protected override int LogLineShown => 1;
}

/// <summary>Khalim's Brain from its chest in the Flayer Dungeon's third level.</summary>
public sealed class FetchKhalimsBrain(QuestServices services) : KhalimsPart(services, AreaId.FlayerDungeonLevel3, ItemId.KhalimsBrain)
{
    /// <inheritdoc/>
    public override string Title => "Khalim's Brain";

    /// <inheritdoc/>
    protected override int LogLineShown => 2;
}

/// <summary>Khalim's Heart from its chest in the Kurast Sewers' second level.</summary>
public sealed class FetchKhalimsHeart(QuestServices services) : KhalimsPart(services, AreaId.SewersLevel2Act3, ItemId.KhalimsHeart)
{
    /// <inheritdoc/>
    public override string Title => "Khalim's Heart";

    /// <inheritdoc/>
    protected override int LogLineShown => 4;
}

/// <summary>
/// Khalim's Flail: the High Council at Travincal (three super uniques with their council members, round the temple
/// where the Compelling Orb stands) fought until one drops the flail, which is picked up.
/// </summary>
public sealed class KhalimsFlail : QuestActivity
{
    private readonly CouncilTactic _council;

    /// <summary>The flail through <paramref name="services"/>, the council fought by <paramref name="council"/>.</summary>
    public KhalimsFlail(QuestServices services, CouncilTactic council)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(council);
        _council = council;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3KhalimsWill;

    /// <inheritdoc/>
    public override string Title => "Khalim's Flail";

    /// <inheritdoc/>
    protected override int LogLineShown => 3;

    // (The High Council met alone, driven out on the way there four times in seven minutes, with 60,000 gold and up to 39,960 of it the mercenary's price: "they lived less than
    // 10 minutes the last time"; run4351 13:53:57-14:02:32, 28 December 2026.)
    /// <inheritdoc/>
    public override bool HasBoss => true;

    /// <inheritdoc/>
    public override AreaId? BossLevel => AreaId.Travincal;

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.KhalimsFlail];

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) =>
        Services.HasItem(ItemId.KhalimsFlail) || KhalimsWillProgress.WillMade(Services);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        q.Log("Khalim's Will: the flail from the High Council at Travincal.");
        await bot.TravelAsync(AreaId.Travincal, cancellationToken).ConfigureAwait(false);
        await _council.FightUntilAsync(() => bot.HasItem(ItemId.KhalimsFlail), cancellationToken).ConfigureAwait(false);
        if (!bot.HasItem(ItemId.KhalimsFlail))
            throw new NavigationStuckException("No Khalim's Flail after the council.");
        q.Log("Khalim's Will: got Khalim's Flail.");
        bot.Proof("got Khalim's Flail");
    }
}

/// <summary>
/// The Compelling Orb at Travincal smashed with Khalim's Will in hand: the will worn in the weapon slot (what was there
/// goes to the inventory), the orb clicked; the stairs down to the Durance of Hate open.
/// </summary>
public sealed class CompellingOrb : QuestActivity
{
    /// <summary>The orb through <paramref name="services"/> (its EquipmentService wears the will).</summary>
    public CompellingOrb(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3KhalimsWill;

    /// <inheritdoc/>
    public override string Title => "The Compelling Orb";

    // How the council is run past by one who walks; null: they fight their way to the orb.
    internal CouncilTactic? Council { get; init; }

    // The runs begun in one game's try.
    private const int MostRuns = 3;

    /// <inheritdoc/>
    protected override int LogLineShown => 6;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => KhalimsWillProgress.OrbSmashed(Services);

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (Council is { } council && bot.Acts.Past is { } past && bot.Acts.LeadOff?.Can() != true
            && await RunToTheOrbAsync(q, council, past, cancellationToken).ConfigureAwait(false))
            return;
        await q.Steps.Say("Khalim's Will: to the Compelling Orb.").Travel(AreaId.Travincal).RunAsync(cancellationToken).ConfigureAwait(false);
        if (bot.Acts.LeadOff?.Can() == true)
        {
            await PastTheCouncilAsync(q, cancellationToken).ConfigureAwait(false);
            return;
        }

        var chain = q.Steps
            .Do(async ct =>
            {
                await bot.WalkAsync(bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb."),
                    arriveWithin: 6, what: "the Compelling Orb", cancellationToken: ct).ConfigureAwait(false);
                await bot.FightRoundObjectAsync(25, ct).ConfigureAwait(false);
            })
            // (Act3.WearWill: the old weapon remembered.)
            .Wield(ItemId.KhalimsWill)
            .Do(async _ =>
            {
                // (It takes two blows. One click and a wait of four seconds for the orb to break, a walk to its other side, and
                // again: eleven seconds in run 2617.)
                await bot.Bus.InvokeAsync<bool>(new StrikeObject(ObjectId.CompellingOrb, () => KhalimsWillProgress.OrbSmashed(bot)), cancellationToken).ConfigureAwait(false);
                await Services.ProofQuestLogAsync($"after the orb ({bot.QuestState(QuestId.Act3KhalimsWill)})", cancellationToken).ConfigureAwait(false);
                // (A throw here leaves the will worn, as before: the town's WearOldWeapon chore puts the weapon back.)
                if (!KhalimsWillProgress.OrbSmashed(bot))
                    throw new NavigationStuckException("The Compelling Orb is not smashed.");
                q.Log("The Compelling Orb is smashed.");
            })
            // (Act3.WearOldWeapon.)
            .PutBackWeapon();
        await chain.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    // One who walks: the will in hand before the character goes there, up to the temple's edge as for the stairs, and from there to the orb past the council. False when no run got there: it is fought for then.
    // (Kessra smashed nothing in five visits, fighting: what was left of the council at the end were three that lightning does not hurt, each some 60 Fire Blasts from its death and its life
    // back at 100 % in between, 85 to 235 of the character's life a second all the while; run4459 21:02:35-21:05:33, 29 December 2026. Runs for the stairs beside the orb, with all of them
    // alive, got there six times of six; 18:22-18:51, 28 December 2026.)
    private async Task<bool> RunToTheOrbAsync(QuestContext q, CouncilTactic council, Navigation.RunPast past, CancellationToken cancellationToken)
    {
        var bot = Services;
        bool Smashed() => KhalimsWillProgress.OrbSmashed(bot);
        bot.Acts.BehindABoss?.Invoke(AreaId.Travincal);
        var smashed = false;
        await q.Steps
            .Say("Khalim's Will: to the Compelling Orb, past the High Council.")
            .Wield(ItemId.KhalimsWill)
            .Travel(AreaId.Travincal)
            .Do(async ct =>
            {
                var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb.");
                for (var runs = 0; runs < MostRuns && !smashed; runs++)
                {
                    if (!council.CanRunToTheTemple())
                        await council.FightUntilAsync(council.CanRunToTheTemple, allDeadIsEnough: true, runUp: true, ct).ConfigureAwait(false);
                    if (!council.CanRunToTheTemple())
                        break;
                    smashed = await past.RunAsync(bot.Grid.GridHere(), orb, 4, "the Compelling Orb", cancellationToken: ct).ConfigureAwait(false)
                        && (await bot.Bus.InvokeAsync<bool>(new StrikeObject(ObjectId.CompellingOrb, Smashed), ct).ConfigureAwait(false) || Smashed());
                }

                if (smashed)
                    await AfterwardsAsync(q, orb, ct).ConfigureAwait(false);
            })
            .PutBackWeapon()
            .RunAsync(cancellationToken).ConfigureAwait(false);
        return smashed;
    }

    // A character who can hop: the will in hand far from the temple, those about the orb led off it, two blows, and out of the game before they are back. The orb
    // breaks for whoever has the will, with the High Council alive as well.
    // (Hell's Council, Toorc Icefist immune to a Sorceress's cold and fire, drove Ysmira out of game after game, and Mephisto and two acts waited behind it;
    // the last of them run4236 08:42:56-08:43:59, 27 December 2026.)
    private async Task PastTheCouncilAsync(QuestContext q, CancellationToken cancellationToken)
    {
        var bot = Services;
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new NavigationStuckException("Travincal has no Compelling Orb.");
        bool Smashed() => KhalimsWillProgress.OrbSmashed(bot);
        await q.Steps
            .Wield(ItemId.KhalimsWill)
            .Do(async ct =>
            {
                if (!await bot.StrikeAmongAsync(ObjectId.CompellingOrb, orb, "Compelling Orb", Smashed, ct).ConfigureAwait(false) && !Smashed())
                    throw new NavigationStuckException("The Compelling Orb is not smashed: no blow took it with the High Council about.");
                await AfterwardsAsync(q, orb, ct).ConfigureAwait(false);
            })
            .PutBackWeapon()
            .RunAsync(cancellationToken).ConfigureAwait(false);
    }

    // The orb smashed among them.
    private async Task AfterwardsAsync(QuestContext q, Point orb, CancellationToken cancellationToken)
    {
        q.Log("The Compelling Orb is smashed.");
        Services.Proof("the Compelling Orb smashed");
        // (Out of the game at once from among them, where their own weapon is put back in town: the stairs take 8 s to open in the game the orb breaks in, and stand
        // open in every later one. 100 % life was 45 % two seconds after the blows, run4238 09:01:06, 27 December 2026.)
        if (Services.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(orb) <= CouncilTactic.Near))
            await Services.NewGameAsync(cancellationToken).ConfigureAwait(false);
    }
}
