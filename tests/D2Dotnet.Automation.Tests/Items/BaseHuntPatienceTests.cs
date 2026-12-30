using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>Rounds of the shops that buy nothing are made again later and later, until something new is wanted.</summary>
public sealed class BaseHuntPatienceTests
{
    private static readonly DateTime Start = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly (string, Difficulty) Character = ("Ayla", Difficulty.Nightmare);
    private static readonly string[] Sword = ["Fara: Broad Sword for Spirit"], Both = [.. Sword, "Larzuk: Voulge for Insight"];

    private readonly BaseHuntPatience _rounds = new();

    // (Elzix asked for the same sword twice in two minutes, as Charsi had not been asked: run4497 06:32:51-06:35:11, 30 December 2026.)
    [Fact]
    public void The_new_asks_are_told_apart_from_those_a_round_had()
    {
        Assert.Equal(Both, _rounds.New(Character, Both).Order(StringComparer.Ordinal));
        _rounds.Made(Character, Sword, bought: false, Start);
        Assert.Equal(["Larzuk: Voulge for Insight"], _rounds.New(Character, Both));
    }

    [Fact]
    public void Each_round_for_nothing_doubles_the_wait()
    {
        var now = Start;
        Assert.True(_rounds.Worth(Character, Sword, now));
        foreach (var minutes in new[] { 30, 60, 120, 240, 480, 480 })
        {
            _rounds.Made(Character, Sword, bought: false, now);
            Assert.False(_rounds.Worth(Character, Sword, now.AddMinutes(minutes - 1)));
            now = now.AddMinutes(minutes);
            Assert.True(_rounds.Worth(Character, Sword, now));
        }
    }

    [Fact]
    public void A_base_not_asked_for_before_is_asked_for_at_once()
    {
        _rounds.Made(Character, Sword, bought: false, Start);
        Assert.True(_rounds.Worth(Character, Both, Start.AddMinutes(1)));
        _rounds.Made(Character, Both, bought: false, Start);
        Assert.False(_rounds.Worth(Character, Sword, Start.AddMinutes(1)));
        _rounds.Made(Character, Both, bought: true, Start);
        Assert.True(_rounds.Worth(Character, Sword, Start.AddMinutes(1)));
    }

    [Fact]
    public void Two_lists_taking_turns_are_not_new_each_time()
    {
        string[] other = ["Larzuk: Voulge for Insight"];
        _rounds.Made(Character, Sword, bought: false, Start);
        _rounds.Made(Character, other, bought: false, Start.AddMinutes(1));
        Assert.False(_rounds.Worth(Character, Sword, Start.AddMinutes(2)));
        _rounds.Made(Character, Sword, bought: false, Start.AddMinutes(31));
        Assert.False(_rounds.Worth(Character, other, Start.AddMinutes(31 + 59)));
    }

    // (The half hour between two looks does not hold back what no shop was asked for yet.)
    [Fact]
    public void Only_what_no_round_asked_for_is_new()
    {
        Assert.False(_rounds.AsksNew(Character, Sword));
        _rounds.Made(Character, Sword, bought: false, Start);
        Assert.False(_rounds.AsksNew(Character, Sword));
        Assert.True(_rounds.AsksNew(Character, Both));
    }
}
