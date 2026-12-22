using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>
/// Their targets: for each kind of attack (a bolt, a blow, an area blast) where the character aimed the last one, as told by
/// <see cref="AttackAimed"/>, a line from them to it with the skill's icon from the game's files at its end; each shown while
/// it was aimed in the last <see cref="Shown"/>, none in town.
/// </summary>
public sealed class TargetLines : IOverlayContributor, IDisposable
{
    /// <summary>How long a target stays drawn once aimed at, when no other of its kind is.</summary>
    public static readonly TimeSpan Shown = TimeSpan.FromSeconds(1.5);

    private readonly IOverlayProjection _projection;
    private readonly SkillArt? _art;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<AttackKind, (AttackAimed Aim, DateTime At)> _last = [];
    private readonly IDisposable _subscription;

    /// <summary>The lines to the aims told on <paramref name="events"/>, placed by <paramref name="projection"/>, their icons from <paramref name="art"/>.</summary>
    public TargetLines(IAutomationEvents events, IOverlayProjection projection, SkillArt? art = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(projection);
        (_projection, _art, _time) = (projection, art, time ?? TimeProvider.System);
        _subscription = events.Subscribe<AttackAimed>(Take);
    }

    /// <summary>Takes an aim in: the last of its kind.</summary>
    public void Take(AttackAimed aim)
    {
        ArgumentNullException.ThrowIfNull(aim);
        lock (_lock)
            _last[aim.Kind] = (aim, _time.GetUtcNow().UtcDateTime);
    }

    /// <summary>The aims of each kind made within <see cref="Shown"/> of <paramref name="now"/>, bolts, blows, then blasts.</summary>
    public IReadOnlyList<AttackAimed> Current(DateTime now)
    {
        lock (_lock)
            return [.. _last.Where(l => now - l.Value.At <= Shown).OrderBy(l => l.Key).Select(l => l.Value.Aim)];
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Player is not { } me || me.Area.IsTown())
        {
            context.Scene.Targets = [];
            return;
        }

        context.Scene.Targets = [.. Current(context.Now).Select(a => new OverlayTarget(a.Kind, a.Skill, _projection.ToClient(me.Position, me.Position), _projection.ToClient(me.Position, a.Target), _art?.Of(a.Skill)))];
    }

    /// <summary>Stops taking the aims in.</summary>
    public void Dispose() => _subscription.Dispose();
}
