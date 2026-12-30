namespace D2Dotnet.Automation.Combat;

/// <summary>
/// When the fight under way is left unfinished: one on the way of a trip by teleport, fought for want of the mana to hop,
/// once the character can hop on; one with who takes no harm from the character, once running past is better. Set by who starts such a fight, asked by the <see cref="FightEngine"/> at each tick.
/// </summary>
// (In the Plains of Despair a potion filled their mana in 3 s, and the fight went on for up to 12 among three packs: dead at
// 00:39 on 2026-12-14, driven out at 00:51.)
public sealed class FightLeave
{
    private Func<bool>? _when;

    /// <summary>True when the fight under way is to be left now.</summary>
    public bool Now => _when?.Invoke() == true;

    /// <summary>Fights are left when <paramref name="when"/> holds, until the scope is disposed, or for what a scope round this one says.</summary>
    public IDisposable When(Func<bool> when)
    {
        ArgumentNullException.ThrowIfNull(when);
        var outer = _when;
        // (Beside what a walk round it leaves for: a run past what takes no harm, and the mana back to hop on.)
        _when = outer is null ? when : () => outer() || when();
        return new Scope(() => _when = outer);
    }

    private sealed class Scope(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
