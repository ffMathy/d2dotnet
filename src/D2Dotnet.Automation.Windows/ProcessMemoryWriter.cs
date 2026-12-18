using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// Writes into the game through the input hook's process handle (<see cref="InputHook.Memory"/>): what
/// <c>InputHook.WriteGame</c> did until stage 19 of the architecture's migration, the same <c>WriteProcessMemory</c> and the same
/// exception when it fails. It lives as long as the hook that made it (the hook owns the handle).
/// </summary>
public sealed class ProcessMemoryWriter : IProcessMemoryWriter
{
    private readonly nint _process;

    internal ProcessMemoryWriter(nint process) => _process = process;

    /// <inheritdoc/>
    public void Write(nuint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        InputHook.Write(_process, (nint)address, data);
    }
}
