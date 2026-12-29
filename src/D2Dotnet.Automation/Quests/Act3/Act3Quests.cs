using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: Act 3's part of the SampleBot's QuestRunner.Quests (Quests.cs), in its order: Khalim's
// eye, brain and heart from their chests, the Gidbinn to Ormus, Lam Esen's Tome to Alkor, the Golden Bird, the flail from
// the High Council (and with it the Blackened Temple), Khalim's Will transmuted and the Compelling Orb smashed with it,
// Mephisto in the Durance of Hate, the act's rewards and waypoints, and their Hell Gate to Act 4. The CompleteAct goal of
// stage 59 builds on it.

/// <summary>Act 3's quests and errands, in the order the bot does them.</summary>
public static class Act3Quests
{
    /// <summary>
    /// Khalim's Eye, Brain and Heart, the Blade of the Old Religion, Lam Esen's Tome, the Golden Bird, Khalim's Flail, Khalim's
    /// Will, the Blackened Temple, the Compelling Orb, the Guardian, the act's rewards and waypoints, and the Hell Gate,
    /// each through <paramref name="services"/>; the moat trick moving by
    /// <paramref name="movement"/> with <paramref name="mobilities"/>.
    /// </summary>
    public static IReadOnlyList<QuestActivity> All(QuestServices services, IItemEvaluator items, IMovement movement,
        IReadOnlyList<IMobility> mobilities)
    {
        var council = new CouncilTactic(services);
        var guardian = new TheGuardian(services, new MephistoMoatTactic(services, movement, mobilities));
        return
        [
            new FetchKhalimsEye(services),
            new FetchKhalimsBrain(services),
            new FetchKhalimsHeart(services),
            new BladeOfTheOldReligion(services),
            new LamEsensTome(services),
            new GoldenBird(services),
            new KhalimsFlail(services, council),
            // (The Will made before the council's quest: the four parts in one item free three cells, room the cube's
            // rejuvenations want; with six free none was made, and the council drove them out four times, 18 December 2026.)
            new TransmuteKhalimsWill(services),
            new BlackenedTemple(services, council),
            new CompellingOrb(services) { Council = council },
            guardian,
            new RewardsActivity(services, items, ActId.Act3),
            new CollectWaypointsActivity(services, ActId.Act3),
            new HellGate(services, guardian),
        ];
    }
}
