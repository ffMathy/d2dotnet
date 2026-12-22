namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A fight to the end followed cast by cast: whom the character shoots and who stands within the blast, who is at them by then, who is dead,
/// and whose blows break their casts. What each takes of them is counted from when it is there to when it dies.
/// </summary>
// (A formula stood here: the kills in a row, stretched by the blows of all of them from the first moment to the last, up to five
// times; every one at them for half of it; a lightning enchanted one's bolts all the while. 184 packs of 14 December 2026, 23:14 to
// 23:55: the sixteen said to take over 1,000 life said 39,759 and took 499 together, held in their blows for 0.3 to 0.9 of the
// time where one in two struck at once. A lightning enchanted one lets its bolts go when it is hit, not by itself:
// classic.battle.net's monster bonuses; purediablo's wiki on it.)
internal static class FightForecast
{
    /// <summary>One of those the character fights.</summary>
    /// <param name="At">How far off it is (the nearest is shot first).</param>
    /// <param name="Arrives">When it is at them, or its shots are, in seconds.</param>
    /// <param name="Shoots">It needs no room beside them.</param>
    /// <param name="PerSecond">What its blows take of them a second once there.</param>
    /// <param name="Flinches">Its blows a second that break a cast.</param>
    /// <param name="Shock">What it gives back each time it is hit.</param>
    /// <param name="Hits">What each cast of theirs takes of its life, by the one the character aims at, from 0 (none) to 1 (dead at once).</param>
    internal sealed record Fighter(double At, double Arrives, bool Shoots, double PerSecond, double Flinches, double Shock, IReadOnlyList<double> Hits);

    /// <summary>What the fight comes to: how long, what was lost to blows, what to the shocks, and the share of it the character was held.</summary>
    internal sealed record Outcome(double Seconds, double Lost, double Shocked, double Held);

    /// <summary>Follows it.</summary>
    /// <param name="foes">Those the character fights; <see cref="Fighter.Hits"/> is by their place in this list.</param>
    /// <param name="turn">What turning to another takes: the aim and the shot's flight.</param>
    /// <param name="cast">A cast.</param>
    /// <param name="flinch">What a broken cast costs.</param>
    /// <param name="room">How many find room beside them.</param>
    /// <param name="most">The longest the character is looked ahead for, what holds them not counted.</param>
    internal static Outcome Follow(IReadOnlyList<Fighter> foes, double turn, double cast, double flinch, int room, double most)
    {
        var life = Enumerable.Repeat(1.0, foes.Count).ToArray();
        int[] order = [.. Enumerable.Range(0, foes.Count).OrderBy(i => foes[i].At)];
        double now = 0, work = 0, lost = 0, shocked = 0, held = 0;
        foreach (var target in order)
        {
            if (life[target] <= 0)
                continue;
            Pass(turn);
            while (life[target] > 0 && work < most)
            {
                Pass(cast);
                for (var i = 0; i < foes.Count; i++)
                {
                    if (life[i] <= 0 || foes[i].Hits[target] <= 0)
                        continue;
                    life[i] -= foes[i].Hits[target];
                    shocked += foes[i].Shock;
                }
            }

            if (work >= most)
                break;
        }

        return new Outcome(now, lost, shocked, now > 0 ? held / now : 0);

        // So much of their work done, in steps short enough for who comes meanwhile.
        void Pass(double seconds)
        {
            for (var left = seconds; left > 1e-9;)
            {
                var step = Math.Min(left, 0.1);
                int[] there = [.. order.Where(i => life[i] > 0 && foes[i].Arrives <= now)];
                int[] at = [.. there.Where(i => foes[i].Shoots), .. there.Where(i => !foes[i].Shoots).OrderByDescending(i => foes[i].PerSecond).Take(room)];
                var holding = Math.Min(0.8, at.Sum(i => foes[i].Flinches) * flinch);
                var takes = step / (1 - holding);
                lost += at.Sum(i => foes[i].PerSecond) * takes;
                held += takes - step;
                now += takes;
                work += step;
                left -= step;
            }
        }
    }
}
