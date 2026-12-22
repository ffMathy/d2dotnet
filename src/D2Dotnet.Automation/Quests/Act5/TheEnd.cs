using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act5;

// Stage 58 of the architecture's migration: the SampleBot's static TheEnd (QuestsAct5.cs) moved verbatim: the bot's calls became the
// seams' (the click on the portal by its unit ILegacyActQuests.UseObjectUnit, the end cinematic SkipEndCinematic, which is
// the library's Interaction.Cinematics.SkipEnd, the game's and the character selection's reads IsInGame and
// IsInCharacterSelection), Bot.Log the quests' logger, BotStopped the AutomationStoppedException it names.

/// <summary>
/// The end of a difficulty, after Baal: Tyrael talked to in the Worldstone Chamber and their red portal taken, the end
/// cinematic skipped (Esc), which leaves the game for the character selection.
/// </summary>
public sealed class TheEnd
{
    private readonly QuestServices _services;
    /// <summary>The end through <paramref name="services"/>.</summary>
    public TheEnd(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>True when the red portal took them out of the game to the character selection.</summary>
    public async Task<bool> EnterAsync(CancellationToken cancellationToken = default)
    {
        var bot = _services;
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            Log("The end: not in the Worldstone Chamber, so no Tyrael and no red portal here.");
            return false;
        }

        if (bot.ReadMonsters().Any(m => m.Class == MonsterId.Tyrael3))
        {
            Log("The end: talking to Tyrael.");
            bot.Proof("Tyrael");
            if (!await bot.Bus.InvokeAsync<bool>(new TalkTo(MonsterId.Tyrael3, Speech: 6), cancellationToken).ConfigureAwait(false))
                Log("The end: Tyrael's dialog did not open.");
        }
        else
        {
            Log("The end: no Tyrael in sight.");
        }

        if (bot.ReadObjects().FirstOrDefault(o => o.Class is ObjectId.LastLastPortal or ObjectId.LastPortal) is not { } portal)
        {
            Log($"The end: no red portal in sight (objects: {string.Join(", ", bot.ReadObjects().Select(o => o.Class).Distinct())}).");
            return false;
        }

        Log($"The end: into the red portal ({portal.Class}) at {portal.Position}.");
        bot.Proof("the red portal");
        try
        {
            await _services.Bus.InvokeAsync<bool>(new UseObject(portal.Class, () => !_services.IsInGame(), portal.Id), cancellationToken).ConfigureAwait(false);
        }
        catch (AutomationStoppedException)
        {
            // (Out of the game while the click was still being checked: what the portal does.)
        }

        // The end cinematic: Esc skips it (only out of the game: in it, Esc opens the menu). The portal leads to
        // Harrogath (measured: in town 4 s after the click), or to the character selection.
        // (Stage 33: the library's Interaction.Cinematics.)
        await _services.SkipEndCinematicAsync(TimeSpan.FromMinutes(6), cancellationToken: cancellationToken).ConfigureAwait(false);

        var selection = _services.IsInCharacterSelection();
        Log(selection ? "The end: at the character selection."
            : _services.IsInGame() ? $"The end: through the red portal, in {bot.ReadPlayer()?.Area}."
            : "The end: neither in a game nor at the character selection after 6 minutes.");
        return selection;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);
}
