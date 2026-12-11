using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Gold farming: with less than 10,000 gold (carried and stashed) above level 10, the guide's farming spots of her
/// difficulty are cleared (their loot picked up and sold) until she has 5,000. Nothing else goes on meanwhile: broke, she
/// cannot repair or buy potions (a broken shield, an empty belt, 17 gold). The spot is the guides' one (SegmentNext,
/// "Best Farming Areas by Level", read 2026-11-30) with the highest monster level she can clear (her level less 2), the
/// lowest when none is: items and gold drops grow with the monster level, and selling items is the guides' main source
/// of gold (Touch, Tap, Play, "How to Farm Gold"). A new game between rounds brings the monsters back.
/// </summary>
internal sealed class GoldFarmQuest : IQuest
{
    // Everything waits for gold: below 1,000 past level 10, farmed to 5,000 before anything else (quests, rewards,
    // waypoints, the Leaf staff); then played on until it falls below 10,000 again.
    // (5,000, not 50,000: the user's call; the Leaf staff costs about 1,000.)
    public const int StartBelow = 1_000, StopAt = 5_000, FromLevel = 11;

    // Something to buy is waiting for gold (the Leaf staff, the mercenary's resurrection): farming until _target.
    private static bool _requested;

    // The gold farmed to: StopAt, or more for a dearer purchase (a resurrection took 11,000).
    private static int _target = StopAt;

    /// <summary>
    /// Asks for gold farming until <paramref name="until"/> (at least <see cref="StopAt"/>): a purchase waiting for the
    /// gold.
    /// </summary>
    public static void Request(string why, int until = StopAt)
    {
        _target = Math.Max(_target, until);
        if (_requested || _farming)
            return;
        _requested = true;
        Bot.Log($"Gold farming first: {why} (to {_target:N0}).");
    }

    private static readonly Dictionary<Difficulty, AreaId[][]> Spots = new()
    {
        [Difficulty.Normal] =
        [
            [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.SewersLevel1Act2], [AreaId.SwampyPitLevel1, AreaId.SwampyPitLevel2, AreaId.SwampyPitLevel3],
            // (The guides' Nightmare and Hell loot spot, and the levelling guides' Normal one.)
            [AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3],
        ],
        [Difficulty.Nightmare] =
        [
            [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.Mausoleum, AreaId.Crypt],
            [AreaId.SewersLevel1Act2, AreaId.SewersLevel2Act2, AreaId.SewersLevel3Act2],
            [AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3],
        ],
        [Difficulty.Hell] =
        [
            [AreaId.Mausoleum], [AreaId.BurialGrounds], [AreaId.PitLevel1, AreaId.PitLevel2], [AreaId.SewersLevel2Act2],
            [AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3], [AreaId.RuinedFane], [AreaId.RuinedTemple],
            [AreaId.FlayerDungeonLevel3], [AreaId.RiverOfFlame], [AreaId.ChaosSanctuary],
        ],
    };

    // Farming until StopAt once started below StartBelow.
    private static bool _farming;

    /// <summary>True while gold is being farmed (until the target is reached).</summary>
    public static bool Farming => _farming;

    public QuestId Id => QuestId.Act1DenOfEvil;

    public string Title => $"Gold farming (to {_target:N0})";

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot)
    {
        if (bot.Reader.ReadMainPlayer() is not { } player || player.Level < FromLevel)
            return true;
        var inventory = bot.Reader.ReadInventory();
        var gold = inventory.Gold + inventory.StashGold.Sum();
        if (!_farming && (gold < StartBelow || (_requested && gold < _target)))
        {
            _farming = true;
            _requested = false;
            Bot.Log($"Gold: {gold}: farming gold until {_target}.");
        }
        else if (_requested && gold >= _target)
        {
            _requested = false;
        }
        else if (_farming && gold >= _target)
        {
            _farming = false;
            _target = StopAt;
            Bot.Log($"Gold: {gold}: done farming.");
        }

        return !_farming;
    }

    public void Run(Bot bot)
    {
        var spot = Spot(bot);
        Bot.Log($"Gold farming in {string.Join(", ", spot)} (monster level {MonsterLevel(bot, spot[0])}): items to sell, the cheapest potions, chests within 30.");
        bot.NoPotions = true;
        bot.ObjectReach = 30;
        bot.PickupReach = 25;
        try
        {
            foreach (var area in spot)
            {
                bot.TravelTo(area);
                bot.ExploreLevel();
                bot.PickUpNearby(30);
            }

            // Loot sold in town, and the monsters back with a new game.
            bot.TravelTo(bot.Town, fight: true);
            bot.VisitTown(D2Dotnet.Automation.Activities.TownVisitProfile.Full, bot.NewUi());
            bot.Session.NewGame();
        }
        finally
        {
            bot.NoPotions = false;
            bot.ObjectReach = 12;
            bot.PickupReach = 15;
        }
    }

    private static int MonsterLevel(Bot bot, AreaId area) =>
        bot.Data.Levels.Find(area)?.MonsterLevelIn(bot.Act.Difficulty) ?? 0;

    // The guide's spot with the highest monster level she can clear, at least two acts below the latest she has reached
    // (easy there: no potions needed); the lowest when none is.
    private static AreaId[] Spot(Bot bot)
    {
        var level = bot.Player().Level;
        var latest = Enum.GetValues<ActId>().Where(bot.HasBeenInAct).DefaultIfEmpty(ActId.Act1).Max();
        var spots = Spots[bot.Act.Difficulty]
            .Where(s => bot.Data.Levels.Find(s[0])?.Act is { } act && (act <= latest - 2 || latest < ActId.Act3 && act == ActId.Act1))
            .OrderBy(s => MonsterLevel(bot, s[0])).ToList();
        if (spots.Count == 0)
            spots = Spots[bot.Act.Difficulty].OrderBy(s => MonsterLevel(bot, s[0])).ToList();
        return spots.LastOrDefault(s => MonsterLevel(bot, s[0]) <= level - 2) ?? spots[0];
    }
}
