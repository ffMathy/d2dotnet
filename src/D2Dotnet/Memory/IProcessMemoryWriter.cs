namespace D2Dotnet.Memory;

/// <summary>
/// Write access to the memory of a game process: data the game reads, such as its hovered-unit record or its skill key
/// bindings. The counterpart of <see cref="IProcessMemory"/>'s reads; on Windows the input hook's process handle
/// writes it (<c>D2Dotnet.Automation.Windows.ProcessMemoryWriter</c>).
/// </summary>
/// <remarks>Implementations must be safe to call from several threads (the hovered unit is written from a thread of its own).</remarks>
public interface IProcessMemoryWriter
{
    /// <summary>Writes <paramref name="data"/> at <paramref name="address"/> of the game.</summary>
    /// <exception cref="InvalidOperationException">The game could not be written (it has closed, or the page is not writable).</exception>
    void Write(nuint address, byte[] data);
}
