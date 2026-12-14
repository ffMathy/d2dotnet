namespace D2Dotnet.Automation.Survival;

/// <summary>How a <see cref="PidController"/> answers: its gains, its filter and its limits.</summary>
public sealed record PidGains
{
    /// <summary>P: output per unit of error (per second, when the output is a rate).</summary>
    public required double Proportional { get; init; }

    /// <summary>I: output per unit of error held for a second.</summary>
    public double Integral { get; init; }

    /// <summary>D: output per unit a second the measurement moves away.</summary>
    public double Derivative { get; init; }

    /// <summary>The time constant of the derivative's low-pass filter: a step shows by two thirds after this long.</summary>
    public TimeSpan DerivativeFilter { get; init; } = TimeSpan.FromSeconds(0.8);

    /// <summary>The most the integral adds to or takes from the output.</summary>
    public double IntegralLimit { get; init; } = double.PositiveInfinity;

    /// <summary>A gap between two samples longer than this starts the controller anew (nothing is known of what went on).</summary>
    public TimeSpan MaxGap { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>What a <see cref="PidController"/> remembers from one sample to the next; the default value is a fresh start.</summary>
/// <param name="At">When the last sample was taken.</param>
/// <param name="Measurement">The last sample.</param>
/// <param name="Slope">The measurement's filtered rate of change, per second.</param>
/// <param name="Integral">The integral's part of the output.</param>
/// <param name="Started">False before the first sample.</param>
public readonly record struct PidState(DateTime At, double Measurement, double Slope, double Integral, bool Started)
{
    /// <summary>
    /// The state with the measurement moved to <paramref name="measurement"/> by something that is not the process (a potion
    /// that heals at once): no slope comes of it.
    /// </summary>
    public PidState MovedTo(double measurement) => this with { Measurement = measurement };
}

/// <summary>One answer of a <see cref="PidController"/>.</summary>
/// <param name="State">What to give the next step.</param>
/// <param name="P">The proportional part.</param>
/// <param name="I">The integral part.</param>
/// <param name="D">The derivative part.</param>
/// <param name="Output">The sum, within the limits.</param>
public readonly record struct PidOutput(PidState State, double P, double I, double D, double Output)
{
    /// <summary>The sum before the limits: above them, the actuator cannot give what is asked.</summary>
    public double Wanted => P + I + D;
}

/// <summary>
/// A PID controller: pure (its memory is a value given in and handed back) and driven by the samples' own times, which may
/// come unevenly. The derivative is taken on the measurement (a moved setpoint gives no kick) and filtered; the integral stops
/// where the output is at a limit and the error would push it further (no windup). It knows nothing of life, mana or potions.
/// </summary>
/// <param name="gains">The gains.</param>
public sealed class PidController(PidGains gains)
{
    /// <summary>The gains.</summary>
    public PidGains Gains => gains;

    /// <summary>The answer to a sample.</summary>
    /// <param name="state">The last answer's state; the default value to start anew.</param>
    /// <param name="setpoint">The value wanted.</param>
    /// <param name="measurement">The value read.</param>
    /// <param name="at">When it was read. A time before the last sample's is a fresh start; the same time again adds nothing.</param>
    /// <param name="min">The least the actuator gives.</param>
    /// <param name="max">The most the actuator gives.</param>
    public PidOutput Step(PidState state, double setpoint, double measurement, DateTime at, double min, double max)
    {
        var elapsed = (at - state.At).TotalSeconds;
        if (!state.Started || elapsed < 0 || elapsed > gains.MaxGap.TotalSeconds)
        {
            state = new PidState(at, measurement, 0, 0, true);
            elapsed = 0;
        }

        var slope = state.Slope;
        if (elapsed > 0)
        {
            var tau = gains.DerivativeFilter.TotalSeconds;
            // (The exact answer of the filter to a ramp over the step, so that one long step and many short ones agree.)
            var weight = tau > 0 ? 1 - Math.Exp(-elapsed / tau) : 1;
            slope += weight * ((measurement - state.Measurement) / elapsed - slope);
        }

        var error = setpoint - measurement;
        var p = gains.Proportional * error;
        var d = -gains.Derivative * slope;
        var integral = state.Integral;
        var more = Math.Clamp(integral + gains.Integral * error * elapsed, -gains.IntegralLimit, gains.IntegralLimit);
        var sum = p + more + d;
        // Anti-windup: at a limit the integral only moves back from it.
        if (!(sum > max && more > integral) && !(sum < min && more < integral))
            integral = more;
        return new PidOutput(new PidState(at, measurement, slope, integral, true), p, integral, d, Math.Clamp(p + integral + d, min, max));
    }
}
