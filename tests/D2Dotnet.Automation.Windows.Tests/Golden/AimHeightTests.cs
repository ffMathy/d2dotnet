using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// <see cref="GameWindowAim.AimHeightFor"/> (was <c>Bot.AimHeightFor</c>, moved at stage 69's step 2; the probe is used
/// only without the input hook): a kind of monster not found under the cursor at any height is looked for again on its
/// next attacks, three in all, before it is kept low (stage 6c of the architecture's migration; it was kept low after the first
/// miss).
/// </summary>
public sealed class AimHeightTests
{
    [GoldenFact]
    public void A_monster_not_hovered_is_looked_for_three_times_then_kept_low()
    {
        // A recorded fight with a monster that is not the hovered unit then: no height puts it under the cursor.
        var (moment, target) = GoldenMoments.All.Where(m => m.Kind == "fight")
            .SelectMany(m => GoldenServices.At(m).Get<MonsterQueries>().Enemies(m.Player.Position, 30).Where(t => m.Snapshot.Hover?.Id != t.Id).Select(t => (m, t)))
            .First();
        var test = GoldenServices.At(moment);
        int Peeks() => test.Input.Sent.Count(i => i.Input == "Peek");

        var searched = new List<int>();
        for (var attack = 0; attack < 4; attack++)
        {
            var before = Peeks();
            Assert.Equal(15, test.Get<IScreenAim>().AimHeightFor(target));
            searched.Add(Peeks() - before);
        }

        // Every height (four) looked at on each of the first three attacks; none on the fourth.
        Assert.Equal([4, 4, 4, 0], searched);
    }
}
