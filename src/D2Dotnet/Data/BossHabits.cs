using System.Collections.Frozen;
using System.Collections.Immutable;

namespace D2Dotnet.Data;

/// <summary>One thing a boss chooses to do, and how often against the others.</summary>
/// <param name="Of">What: a swing (<c>A1</c>, <c>A2</c>) or a skill's name in skills.txt, as <see cref="MonsterMove.Of"/>; empty for a walk.</param>
/// <param name="Weight">Its chance against the others' (the game's own numbers).</param>
/// <param name="Leans">
/// What it gains when their resistance to its element is the lower of fire and lightning, and loses when it is the higher (the
/// game reads both of theirs before it chooses).
/// </param>
/// <param name="Named">What a player calls it.</param>
public sealed record BossMove(string Of, int Weight, int Leans, string Named);

/// <summary>How a boss chooses what to do: from afar (in sight, within 25) and at their side.</summary>
/// <param name="Afar">Its choices when the character fights it from afar.</param>
/// <param name="Near">Its choices when the character stands beside it.</param>
public sealed record BossHabit(ImmutableArray<BossMove> Afar, ImmutableArray<BossMove> Near);

/// <summary>
/// How often an act boss does what, by its way of fighting (monstats.txt's <c>AI</c>). Monstats.txt has no numbers for it
/// (Diablo's <c>aip</c> are empty): the game's code chooses, so the numbers are its own as D2MOO has them. A boss not here
/// is taken to do each of its moves as often as the others.
/// </summary>
public static class BossHabits
{
    // Diablo, D2MOO's AITHINK_Fn051_Diablo (source/D2Game/src/AI/AiThink.cpp), its chance array by what each index does
    // (2 A1, 3 A2, 5 Skill1 DiabLight, 6 Skill3 DiabFire, 7 Skill2 DiabCold, 8 Skill4 DiabWall, 9 Skill7 DiabPrison,
    // 10 Skill5 DiabRun, 12 a walk at them). From afar in sight: 5 = 25, 6 = 25, 8 = 15, 9 = 20, 10 = 10, 12 = 20; 6 and 8
    // 10 more or less by their fire against their lightning resistance. The prison is let be in Normal and Nightmare while fewer
    // than two are about; with their mercenary there are two, so it is counted. At their side: 2 = 40, 3 = 70, 5 = 40, 6 = 24
    // (10 more or less, as above), 7 = 40, 8 = 15. Diablo's charge ends in a swing (gamerguides' Diablo guide), so it is
    // counted as A1. The names are the guides' (gamerguides, segmentnext, the Arreat Summit's Diablo page).
    private static readonly BossHabit Diablo = new(
        [
            new("DiabLight", 25, 0, "the red lightning hose"), new("DiabFire", 25, 10, "the fire nova"), new("DiabWall", 15, 10, "the firestorm"),
            new("DiabPrison", 20, 0, "the bone prison"), new("A1", 10, 0, "their charge"), new("", 20, 0, ""),
        ],
        [
            new("A1", 40, 0, "their claws"), new("A2", 70, 0, "their claws"), new("DiabLight", 40, 0, "the red lightning hose"),
            new("DiabFire", 24, 10, "the fire nova"), new("DiabCold", 40, 0, "their cold touch"), new("DiabWall", 15, 10, "the firestorm"),
        ]);

    private static readonly FrozenDictionary<string, BossHabit> ByAi = new Dictionary<string, BossHabit>(StringComparer.OrdinalIgnoreCase)
    {
        ["Diablo"] = Diablo,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The habit of the way of fighting <paramref name="ai"/>; null where the game's numbers are not written down.</summary>
    /// <param name="ai">monstats.txt's <c>AI</c>.</param>
    public static BossHabit? Of(string ai) => ByAi.GetValueOrDefault(ai ?? "");
}
