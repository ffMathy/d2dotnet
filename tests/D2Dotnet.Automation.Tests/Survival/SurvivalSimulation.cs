using System.Globalization;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>What was done to them in a fight: the life lost at each moment, whatever the character drank meanwhile.</summary>
/// <param name="Name">What it is taken from.</param>
/// <param name="Max">Their whole life, in points.</param>
/// <param name="Start">Their life at the start.</param>
/// <param name="Near">The monsters within 15 of them.</param>
/// <param name="Losses">When (seconds from the start) and how much.</param>
public sealed record LifeTrace(string Name, double Max, double Start, int Near, IReadOnlyList<(double At, double Loss)> Losses)
{
    /// <summary>The seconds it goes on.</summary>
    public double Length => Losses[^1].At + 1;

    /// <summary>
    /// The traces of <c>LifeTraces.txt</c>, a line each: name, whole life, life at the start, monsters near, "died", and the
    /// losses as seconds:points. The fights that ended in a death go on as they were for 3 s more (dead or gone, nothing more
    /// was recorded; who lives longer is hit on).
    /// </summary>
    public static IReadOnlyList<LifeTrace> Recorded { get; } = [.. File.ReadAllLines(Path.Combine(Folder(), "LifeTraces.txt")).Where(l => l.Length > 0 && l[0] != '#').Select(Parse)];

    private static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static LifeTrace Parse(string line)
    {
        var cells = line.Split('|');
        double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
        var losses = cells[5].Split(' ').Select(l => l.Split(':')).Select(l => (At: Number(l[0]), Loss: Number(l[1]))).ToList();
        if (cells[4] == "died")
        {
            var end = losses[^1].At;
            var last = losses.Where(l => l.At > end - 3).ToList();
            losses.AddRange(last.Select(l => (l.At + 3, l.Loss)));
        }

        return new LifeTrace(cells[0], Number(cells[1]), Number(cells[2]), int.Parse(cells[3], CultureInfo.InvariantCulture), losses);
    }
}

/// <summary>How a fight ended, and what it took.</summary>
/// <param name="End">How.</param>
/// <param name="Lowest">The lowest life, percent.</param>
/// <param name="Drunk">The potions drunk.</param>
/// <param name="Log">Each decision, in words.</param>
public sealed record SimulationResult(SimulationEnd End, double Lowest, IReadOnlyList<ItemId> Drunk, IReadOnlyList<string> Log);

/// <summary>How a fight ended.</summary>
public enum SimulationEnd
{
    /// <summary>The character stood it to the end.</summary>
    Stood,

    /// <summary>Dead.</summary>
    Died,

    /// <summary>Out of the game.</summary>
    LeftGame,

    /// <summary>In town through a portal.</summary>
    ToTown,
}

/// <summary>
/// Their life under a trace's blows with a survival policy deciding, without the game: their life, the belt, the potions over time
/// as the game gives them (<see cref="PotionsAtWork"/>; doubled by a chance drawn the same for every policy), the delay of a
/// key, of a portal and of the menu.
/// </summary>
public static class SurvivalSimulation
{
    private const double Step = 0.05, KeyShows = 0.6, MenuTakes = 0.5;

    private static readonly DateTime T0 = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Point Here = new(5000, 5000);

    /// <summary>A belt with these potions from column to column, row above row.</summary>
    public static IReadOnlyList<ItemId> Belt(params (ItemId Potion, int Count)[] potions) => [.. potions.SelectMany(p => Enumerable.Repeat(p.Potion, p.Count))];

    /// <summary>The fight of <paramref name="trace"/> with <paramref name="belt"/> (16 places, the first four the bottom row).</summary>
    /// <param name="policy">What decides.</param>
    /// <param name="trace">What is done to them.</param>
    /// <param name="belt">The potions, a column four of them.</param>
    /// <param name="portalTakes">The seconds a town portal takes, open and through.</param>
    /// <param name="stay">Never leaves, whatever the policy says: whether leaving was needed.</param>
    /// <param name="portals">The town portals the character can open.</param>
    /// <param name="checkEvery">The seconds from one survival check to the next (0.1 to 0.3 in the logs, more in a long cast or walk).</param>
    public static SimulationResult Run(ISurvivalPolicy policy, LifeTrace trace, IReadOnlyList<ItemId> belt, double portalTakes = 1.8, bool stay = false, int portals = 5, double checkEvery = 0.15)
    {
        var effects = PotionEffects.BuiltIn;
        var columns = Enumerable.Range(0, 4).Select(_ => new Queue<ItemId>()).ToArray();
        for (var i = 0; i < belt.Count; i++)
            columns[i / 4].Enqueue(belt[i]);
        var chance = new Random(7);
        var doubled = Enumerable.Range(0, 40).Select(_ => chance.NextDouble() < 0.62).ToArray();
        var monsters = Enumerable.Range(0, trace.Near).Select(i => new Monster { Class = MonsterId.Zombie, Position = new Point(Here.X + 6 + i % 4, Here.Y) }).ToList();

        double life = trace.Start, lowest = life;
        var work = default(PotionsAtWork);
        var pressed = new Queue<(double Shows, ItemId Potion)>();
        var (drunk, log) = (new List<ItemId>(), new List<string>());
        var history = new VitalsHistory();
        var drinks = new List<PotionDrunk>();
        var timers = new SurvivalTimers();
        var (leaves, inTown, nextCheck, loss) = (double.PositiveInfinity, double.PositiveInfinity, 0.0, 0);
        for (var t = 0.0; t <= trace.Length; t += Step)
        {
            while (pressed.Count > 0 && pressed.Peek().Shows <= t)
            {
                var effect = effects.Of(pressed.Dequeue().Potion, CharacterClass.Sorceress)!.Value;
                life = Math.Min(trace.Max, life + trace.Max * effect.AtOnce / 100);
                if (effect.Seconds > 0)
                    work = work.With(effect with { Amount = effect.Amount * (doubled[drunk.Count % doubled.Length] ? 2 : 1) });
            }

            life = Math.Min(trace.Max, life + work.In(Step));
            work = life >= trace.Max ? default : work.After(Step);
            for (; loss < trace.Losses.Count && trace.Losses[loss].At <= t; loss++)
                life -= trace.Losses[loss].Loss;
            lowest = Math.Min(lowest, life);
            if (life < 1)
                return Result(SimulationEnd.Died);
            if (t >= leaves)
                return Result(SimulationEnd.LeftGame);
            if (t >= inTown)
                return Result(SimulationEnd.ToTown);
            if (t < nextCheck || !double.IsPositiveInfinity(leaves))
                continue;
            nextCheck = t + checkEvery;

            var now = T0.AddSeconds(t);
            var percent = (int)(100 * life / trace.Max);
            var forecast = work.Amount > 0 ? (int)Math.Min(100, 100 * (life + work.Amount) / trace.Max) : (int?)null;
            var reading = new LifeReading(now, percent) { LifePoints = new VitalReading(now, Math.Floor(life), trace.Max, forecast) };
            history.Add(reading, AreaId.ChaosSanctuary);
            var decision = policy.Evaluate(new SurvivalContext
            {
                Now = now,
                Life = percent,
                Mana = 100,
                Vitals = reading,
                LifeSeen = [.. history.Seen],
                Drunk = drinks,
                Timers = timers,
                Area = AreaId.RiverOfFlame,
                Position = Here,
                Class = CharacterClass.Sorceress,
                Difficulty = Difficulty.Nightmare,
                Retreating = !double.IsPositiveInfinity(inTown),
                TownPortals = portals,
                Enemies = monsters,
                Belt = new Belt { Equipped = ItemId.PlatedBelt, Items = [.. columns.SelectMany((c, x) => c.Select((p, y) => Potion(p, x, y)))] },
            });
            if (decision.Action is SurvivalAction.Continue)
                continue;
            log.Add(string.Create(CultureInfo.InvariantCulture, $"{t:F1} s, life {percent}%: {decision}"));
            switch (decision.Action)
            {
                case SurvivalAction.LeaveGame when !stay:
                    leaves = t + MenuTakes;
                    break;
                case SurvivalAction.Retreat when !stay:
                    inTown = t + portalTakes;
                    timers = timers with { LastFleeToTown = now };
                    break;
                default:
                    if (decision.BeltPotion is not { } potion)
                        break;
                    columns[potion.Position.X].Dequeue();
                    drunk.Add(potion.Class);
                    drinks.Add(new PotionDrunk(potion.Class, now));
                    pressed.Enqueue((t + KeyShows, potion.Class));
                    timers = timers with
                    {
                        LastPotion = now,
                        LastRejuvenation = decision.Emergency ? now : timers.LastRejuvenation,
                        LastHealing = decision.Need == PotionType.Healing ? now : timers.LastHealing,
                    };
                    // (The old check forgot the life seen at a rejuvenation.)
                    if (decision.Emergency && policy is ThresholdSurvivalPolicy)
                        history.Clear();
                    break;
            }
        }

        return Result(SimulationEnd.Stood);

        SimulationResult Result(SimulationEnd end) => new(end, 100 * lowest / trace.Max, drunk, log);
    }

    private static Item Potion(ItemId id, int column, int row)
    {
        var code = PotionEffects.BuiltIn.KindOf(id) switch
        {
            PotionType.Healing => ItemTypeCode.HealingPotion,
            PotionType.Rejuvenation => ItemTypeCode.RejuvPotion,
            _ => ItemTypeCode.ManaPotion,
        };
        return new Item
        {
            Class = id,
            Info = new ItemInfo(id, ItemKind.Misc, id.ToString(), "", "", "", "", "", code, 1, 1, 0, 0),
            Position = new Point(column, row),
            Location = ItemLocation.Belt,
        };
    }
}
