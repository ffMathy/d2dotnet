namespace D2Dotnet.Automation.Town;

// Stage 69 (step 14) of the architecture's migration: gold farming asked for by the mercenary's hire (a resurrection or a hire the character
// cannot pay), which it asked of the SampleBot's bot through ILegacyMercenary.RequestGold (Bot.Funds.Request). The
// funds requests are Farming's (L4), which the town (L3) may not use: this role of the town's is what it asks, and
// Farming's FundsRequests implements it.

/// <summary>Gold farming asked for, before a purchase.</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Farming.FundsRequests"/>. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IGoldRequests"/></example>
public interface IGoldRequests
{
    /// <summary>Asks for gold farming for <paramref name="forWhat"/>, which costs <paramref name="gold"/>.</summary>
    /// <param name="gold">What it costs: how much more is farmed is the farming's own rule.</param>
    /// <param name="forWhat">What it is for, as a player says it ("a mercenary").</param>
    void Request(int gold, string forWhat);

    /// <summary>It is bought: gold is not farmed for <paramref name="forWhat"/> any more (nothing when that was not what was asked for).</summary>
    /// <param name="forWhat">What it was asked for, as in <see cref="Request"/>.</param>
    void Bought(string forWhat);
}
