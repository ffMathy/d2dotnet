using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: Act 3's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Khalim's
// eye, brain and heart from their chests, the Gidbinn to Ormus, Lam Esen's Tome to Alkor, the Golden Bird, the flail from
// the High Council (and with it the Blackened Temple), Khalim's Will transmuted and the Compelling Orb smashed with it,
// Mephisto in the Durance of Hate, the act's rewards and waypoints, and his Hell Gate to Act 4. The CompleteAct goal of
// stage 59 builds on it.

/// <summary>Act 3's quests and errands, in the order the bot does them.</summary>
public static class Act3Quests
{
    /// <summary>
    /// Khalim's Eye, Brain and Heart, the Blade of the Old Religion, Lam Esen's Tome, the Golden Bird, Khalim's Flail, the
    /// Blackened Temple, Khalim's Will, the Compelling Orb, the Guardian, the act's rewards and waypoints, and the Hell Gate,
    /// each through <paramref name="services"/> and <paramref name="acts"/>; the moat trick moving by
    /// <paramref name="movement"/> with <paramref name="mobilities"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, ILegacyActQuests acts, IItemEvaluator items, IMovement movement,
        IReadOnlyList<IMobility> mobilities)
    {
        var council = new CouncilTactic(services, acts);
        return
        [
            new FetchKhalimsEye(services),
            new FetchKhalimsBrain(services),
            new FetchKhalimsHeart(services),
            new BladeOfTheOldReligion(services, acts),
            new LamEsensTome(services, acts),
            new GoldenBird(services, acts),
            new KhalimsFlail(services, council),
            new BlackenedTemple(services, acts, council),
            new TransmuteKhalimsWill(services),
            new CompellingOrb(services, acts),
            new TheGuardian(services, acts, new MephistoMoatTactic(services, acts, movement, mobilities)),
            new RewardsActivity(services, acts, items, ActId.Act3),
            new CollectWaypointsActivity(services, acts, ActId.Act3),
            new HellGate(services, acts),
        ];
    }
}
