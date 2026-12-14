using D2Dotnet.Automation;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Tools.Commands;

/// <summary>
/// <c>d2dotnet run character-screen</c>: the game's own character screen opened and pictured, beside the numbers the bot and
/// its panel take from the game's memory: whether they agree.
/// </summary>
public sealed class CharacterScreenCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run character-screen";

    /// <inheritdoc />
    public override string Usage => "the game's character screen opened and pictured, beside the resistances and stats read from memory";

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var (reader, output) = (session.Reader, session.Output);
        var input = session.Services.GetRequiredService<IGameInput>();
        var key = reader.ReadKeyBindings().CharacterScreen;
        session.Services.GetRequiredService<D2Dotnet.Automation.Diagnostics.IActivityReporter>().Step = "Comparing this panel with the game's own character screen";
        if (!reader.ReadMenus().Character)
            input.Press(key);
        for (var waits = 0; waits < 40 && !reader.ReadMenus().Character; waits++)
            await session.Clock.DelayAsync(TimeSpan.FromMilliseconds(50), "CharacterScreen", cancellationToken).ConfigureAwait(false);
        if (!reader.ReadMenus().Character)
        {
            output.WriteLine("The character screen did not open.");
            return 1;
        }

        // (Drawn a moment after it counts as open.)
        await session.Clock.DelayAsync(TimeSpan.FromMilliseconds(600), "CharacterScreen", cancellationToken).ConfigureAwait(false);
        var me = session.Agent.State.Player;
        var difficulty = session.Services.GetRequiredService<GearEvaluator>().Difficulty;
        string Resist(string name, StatId stat, StatId cap) =>
            $"{name} {GearValue.ShownResist(me.GetStat(stat) ?? 0, me.GetStat(cap) ?? 0, difficulty)}";
        output.WriteLine($"From the game's memory, {difficulty}: {Resist("fire", StatId.FireResist, StatId.MaxFireResist)}, {Resist("cold", StatId.ColdResist, StatId.MaxColdResist)}, "
            + $"{Resist("lightning", StatId.LightningResist, StatId.MaxLightningResist)}, {Resist("poison", StatId.PoisonResist, StatId.MaxPoisonResist)}; life {me.GetStat(StatId.Life)} of {me.GetStat(StatId.MaxLife)}, "
            + $"mana {me.GetStat(StatId.Mana)} of {me.GetStat(StatId.MaxMana)}, strength {me.GetStat(StatId.Strength)}, dexterity {me.GetStat(StatId.Dexterity)}, vitality {me.GetStat(StatId.Vitality)}, energy {me.GetStat(StatId.Energy)}.");
        output.WriteLine($"Picture: {session.Screenshot("character-screen")}");
        input.Press(key);
        return 0;
    }
}
