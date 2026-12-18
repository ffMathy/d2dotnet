namespace D2Dotnet.Automation.Steps.Panels;

// Stage 69 of the architecture's migration (step 6): what the ILegacyNpcDialog and ILegacySession seams' dialog members were (the
// bot's forwarders to Interaction.NpcInteractor's OpenDialogAsync and CloseDialogAsync), as a role of this layer: the NPC
// menu (NpcDialog, L2) may not call up into the NpcInteractor (L3), so the NpcInteractor implements this and is handed
// down. A role, not a seam: it stays after stage 69.

/// <summary>Opens and closes an NPC's dialog: walks up to the NPC and clicks them; Esc closes it.</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Interaction.NpcInteractor"/>. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="INpcDialogOpener"/></example>
public interface INpcDialogOpener
{
    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    /// <param name="npc">The NPC.</param>
    /// <param name="cancellationToken">Ends the walk and the waits early.</param>
    Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task CloseDialogAsync(CancellationToken cancellationToken = default);
}
