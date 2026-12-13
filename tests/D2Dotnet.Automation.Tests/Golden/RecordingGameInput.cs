using D2Dotnet.Automation.Diagnostics.Recording;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>The input a golden test's roles (<c>GoldenServices</c>) send: kept in order, sent nowhere; a test can act on each.</summary>
internal sealed class RecordingGameInput : IGameInput
{
    private (int X, int Y) _aim;

    /// <summary>The inputs sent, as a recording holds them.</summary>
    public List<RecordedInput> Sent { get; } = [];

    /// <summary>Called after each input is kept (a test's stand-in for the game's answer to it).</summary>
    public Action<RecordedInput>? OnSent { get; set; }

    private void Send(RecordedInput input)
    {
        Sent.Add(input);
        OnSent?.Invoke(input);
    }

    public void AimAt((int X, int Y) screen) => _aim = screen;

    public void LeftClick() => Send(new RecordedInput(nameof(LeftClick), _aim));

    public void RightClick() => Send(new RecordedInput(nameof(RightClick), _aim));

    public void ShiftLeftClick() => Send(new RecordedInput(nameof(ShiftLeftClick), _aim));

    public void RightClickStandingStill() => Send(new RecordedInput(nameof(RightClickStandingStill), _aim));

    public void PressKey(int virtualKey) => Send(new RecordedInput(nameof(PressKey), _aim, virtualKey));

    public void ShiftPressKey(int virtualKey) => Send(new RecordedInput(nameof(ShiftPressKey), _aim, virtualKey));

    public void TypeText(string text) => Send(new RecordedInput(nameof(TypeText), Text: text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        Send(new RecordedInput(nameof(Peek), screen));
        return read();
    }
}
