using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

/// <summary>
/// When the last purchase was clicked, for every shop panel of the run: the game sells nothing for a click within half a
/// second of the last purchase's, whichever goods it is on and whichever panel sent it (a town visit has its own). Kept for
/// one purchase's loop only, the first mana potion was clicked 133 ms after the last healing one, refused, and none bought.
/// </summary>
public sealed class PurchasePace
{
    /// <summary>The last purchase's click; null: none yet.</summary>
    public DateTimeOffset? LastClick { get; set; }

    /// <summary>Whose shop was opened last, whichever panel opened it: the one open, while one is.</summary>
    internal MonsterId? OpenWith { get; set; }

    /// <summary>
    /// Whether a right click with Shift held buys more than one (a belt's worth of potions, a tome's of scrolls): false once
    /// one such click brought a single one and none before it more, so the rest of the run buys them one by one and asks no price first.
    /// </summary>
    public bool FillsWork { get; set; } = true;

    private bool _filled;

    /// <summary>Notes how many a fill brought: a single one counts against the fills only while none has brought more.</summary>
    /// <param name="got">How many.</param>
    // (One mana potion for a belt with room for more, after a dozen fills that worked, and every tome of scrolls after it was bought scroll by scroll: 19 in 13 s, 17 in
    // 11 s, 19 in 13 s, against 0.8 s; run4395 01:15:51-01:32:28, 29 December 2026.)
    internal void Filled(int got) => FillsWork = (_filled |= got > 1) || got != 1;
}
