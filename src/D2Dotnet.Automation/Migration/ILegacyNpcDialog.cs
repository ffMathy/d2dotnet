namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the NPC menu (Steps.Panels.NpcDialog) moved at stage 22, before
// what opens and closes an NPC's dialog (walking up to them, the click, the Esc: Bot.OpenDialog and Bot.CloseDialog,
// NpcInteractor since stage 33, which the bot forwards to: a panel, L2, may not call up into L3, so this seam stays
// until the composition root hands the panel a callback) and before the aim at a point of the world (Bot.Aim, the window's projection). The SampleBot's
// Bot implements it; it goes when the last of these moves.

/// <summary>What the NPC menu still borrows from the SampleBot's bot: opening and closing a dialog, and the aim.</summary>
public interface ILegacyNpcDialog
{
    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task CloseDialogAsync(CancellationToken cancellationToken = default);

    /// <summary>Aims the next click or key at <paramref name="target"/>, and returns where that is on screen.</summary>
    /// <param name="player">Where the player stands.</param>
    /// <param name="target">The point aimed at.</param>
    /// <param name="aimHeight">How far above the point's ground to aim, in pixels at a height of 720.</param>
    (int X, int Y) Aim(Point player, Point target, int aimHeight);
}
