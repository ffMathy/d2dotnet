using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>Rounds of the shops that buy nothing are made again later and later, until something new is wanted.</summary>
public sealed class BaseHuntPatienceTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly StoreKey Her = StoreKey.ForCharacterDifficulty("base-hunt-rounds", "Her", Difficulty.Nightmare);
    private static readonly string[] Sword = ["Fara: Broad Sword for Spirit"], Both = [.. Sword, "Larzuk: Voulge for Insight"];

    private readonly string _folder = Directory.CreateTempSubdirectory("hunt-patience").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Each_round_for_nothing_doubles_the_wait_over_restarts_too()
    {
        var now = Start;
        Assert.True(Rounds().Worth(Her, Sword, now));
        foreach (var minutes in new[] { 30, 60, 120, 240, 480, 480 })
        {
            Rounds().Made(Her, Sword, bought: false, now);
            Assert.False(Rounds().Worth(Her, Sword, now.AddMinutes(minutes - 1)));
            now = now.AddMinutes(minutes);
            Assert.True(Rounds().Worth(Her, Sword, now));
        }
    }

    [Fact]
    public void A_base_not_asked_for_before_is_asked_for_at_once()
    {
        Rounds().Made(Her, Sword, bought: false, Start);
        Assert.True(Rounds().Worth(Her, Both, Start.AddMinutes(1)));
        Rounds().Made(Her, Both, bought: false, Start);
        Assert.False(Rounds().Worth(Her, Sword, Start.AddMinutes(1)));
        Rounds().Made(Her, Both, bought: true, Start);
        Assert.True(Rounds().Worth(Her, Sword, Start.AddMinutes(1)));
    }

    [Fact]
    public void Two_lists_taking_turns_are_not_new_each_time()
    {
        string[] other = ["Larzuk: Voulge for Insight"];
        Rounds().Made(Her, Sword, bought: false, Start);
        Rounds().Made(Her, other, bought: false, Start.AddMinutes(1));
        Assert.False(Rounds().Worth(Her, Sword, Start.AddMinutes(2)));
        Rounds().Made(Her, Sword, bought: false, Start.AddMinutes(31));
        Assert.False(Rounds().Worth(Her, other, Start.AddMinutes(31 + 59)));
    }

    // (The half hour between two looks does not hold back what no shop was asked for yet.)
    [Fact]
    public void Only_what_no_round_asked_for_is_new()
    {
        Assert.False(Rounds().AsksNew(Her, Sword));
        Rounds().Made(Her, Sword, bought: false, Start);
        Assert.False(Rounds().AsksNew(Her, Sword));
        Assert.True(Rounds().AsksNew(Her, Both));
    }

    private BaseHuntPatience Rounds() => new(new DataFolder(_folder));
}
