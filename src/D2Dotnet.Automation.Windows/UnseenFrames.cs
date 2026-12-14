using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// Keeps the game at its full frame rate while nobody can see its window. With VSync on the game waits for Windows to
/// show each frame, and while the session is locked or the display off Windows does so a few times a second only: the game
/// looked at its input, and moved the world the bot reads, 4 to 6 times a second instead of 30. While the bot plays, the
/// game's frames are handed over without that wait (a sync interval of 0 for <c>IDXGISwapChain::Present</c>); the game's
/// own frame rate cap still holds. Only in the game's memory: its settings stay as the player made them, and on
/// <see cref="Dispose"/> its own interval is back.
/// </summary>
/// <remarks>
/// Measured 2026-12-14, the session locked, VSync on, a cap of 30: 6 frames a second and 196 ms for a message to be
/// answered; with this 30 frames and 20 ms. dxgi.dll is at the same address in every process of a boot, so the slot of
/// Present in its function table is found with a swap chain of this process. One page in the game holds the stub and its
/// data; a later run finds it again by its magic.
/// </remarks>
internal sealed partial class UnseenFrames : IDisposable
{
    // The page: where Present is, how often it was called, what it was last asked, and the interval put in its place
    // (below 0: none).
    private const int Original = 0x00, Calls = 0x08, AskedInterval = 0x10, AskedFlags = 0x14, Interval = 0x18, Magic = 0xF0, Stub = 0x100;
    private static readonly ImmutableArray<byte> MagicBytes = [.. "D2DPRES1"u8];

    // IDXGISwapChain::Present's place in the function table (IUnknown 3, IDXGIObject 4, IDXGIDeviceSubObject 1 before it).
    private const int PresentIndex = 8;

    private readonly nint _process;
    private readonly nint _page;

    private UnseenFrames(nint process, nint page)
    {
        _process = process;
        _page = page;
    }

    /// <summary>The frames the game has handed over since the first bot of this game started.</summary>
    public long Frames => BitConverter.ToInt64(InputHook.Read(_process, _page + Calls, 8));

    /// <summary>Puts the stub in the game (or finds an earlier run's) and turns it on; null when that fails (logged): the game then runs as it does.</summary>
    /// <param name="processId">The game's process.</param>
    /// <param name="logger">Where what happened is logged.</param>
    public static UnseenFrames? Install(int processId, ILogger<UnseenFrames>? logger = null)
    {
        var log = (ILogger?)logger ?? NullLogger.Instance;
        var process = InputHook.OpenForWriting(processId);
        if (process == 0)
        {
            LogFailed(log, $"cannot open the game for writing (error {Marshal.GetLastPInvokeError()})");
            return null;
        }

        try
        {
            var slot = PresentSlot();
            var present = (nint)BitConverter.ToInt64(InputHook.Read(process, slot, 8));
            var page = IsOurs(process, present - Stub) ? present - Stub : 0;
            if (page == 0)
            {
                page = Place(process, present);
                InputHook.WriteProtected(process, slot, BitConverter.GetBytes((long)(page + Stub)));
            }

            var frames = new UnseenFrames(process, page);
            frames.Use(0);
            LogInstalled(log);
            return frames;
        }
        catch (Exception e) when (e is InvalidOperationException or COMException or DllNotFoundException)
        {
            LogFailed(log, e.Message);
            InputHook.Close(process);
            return null;
        }
    }

    /// <summary>The game's own sync interval is back.</summary>
    public void Dispose()
    {
        // (A game that has closed has nothing to put back.)
        try { Use(-1); }
        catch (InvalidOperationException) { }
        InputHook.Close(_process);
    }

    // The interval Present gets, or below 0 the one the game asks for.
    private void Use(int interval) => InputHook.Write(_process, _page + Interval, BitConverter.GetBytes(interval));

    /// <summary>A new page in <paramref name="process"/> with the stub in front of <paramref name="present"/>, not yet on.</summary>
    internal static nint Place(nint process, nint present)
    {
        var page = InputHook.Allocate(process);
        InputHook.Write(process, page + Original, BitConverter.GetBytes((long)present));
        InputHook.Write(process, page + Interval, BitConverter.GetBytes(-1));
        InputHook.Write(process, page + Stub, Code(page));
        InputHook.Write(process, page + Magic, MagicBytes.ToArray());
        return page;
    }

    /// <summary>The stub of a page (<see cref="Place"/>) and the place of the interval it puts in, for the tests.</summary>
    internal static (nint Stub, nint Interval, nint Calls) Parts(nint page) => (page + Stub, page + Interval, page + Calls);

    // Present(this rcx, UINT interval edx, UINT flags r8d): counted, what was asked kept, the interval replaced, passed on.
    private static byte[] Code(nint page)
    {
        var a = new InputHook.Assembler(page + Stub);
        a.RipRelative([0xF0, 0x48, 0xFF, 0x05], page + Calls);      // lock inc qword [calls]
        a.RipRelative([0x89, 0x15], page + AskedInterval);          // mov [asked], edx
        a.RipRelative([0x44, 0x89, 0x05], page + AskedFlags);       // mov [flags], r8d
        a.RipRelative([0x83, 0x3D], page + Interval, [0x00]);       // cmp dword [interval], 0
        a.JumpShort(0x7C, "original");                              // jl original
        a.RipRelative([0x8B, 0x15], page + Interval);               // mov edx, [interval]
        a.Label("original");
        a.RipRelative([0xFF, 0x25], page + Original);               // jmp [original]
        return a.Build();
    }

    private static bool IsOurs(nint process, nint page)
    {
        try
        {
            return InputHook.Read(process, page + Magic, MagicBytes.Length).AsSpan().SequenceEqual(MagicBytes.AsSpan());
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // Where dxgi keeps the address of Present: from a swap chain made here for a window nobody sees, on the software
    // device, and let go of at once.
    private static unsafe nint PresentSlot()
    {
        var window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 8, 8, 0, 0, 0, 0);
        if (window == 0)
            throw new InvalidOperationException($"no window for a swap chain (error {Marshal.GetLastPInvokeError()})");
        nint chain = 0, device = 0, context = 0;
        try
        {
            var description = new SwapChainDescription
            {
                Width = 8, Height = 8, Format = 28 /* R8G8B8A8 */, Samples = 1, Usage = 0x20 /* render target */,
                Buffers = 2, Window = window, Windowed = 1, SwapEffect = 4, /* flip, discard */
            };
            Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(0, 5 /* WARP */, 0, 0, 0, 0, 7, in description, out chain, out device, 0, out context));
            return *(nint*)chain + PresentIndex * sizeof(nint);
        }
        finally
        {
            foreach (var one in new[] { chain, context, device })
                if (one != 0)
                    Marshal.Release(one);
            DestroyWindow(window);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDescription
    {
        public uint Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrder, Scaling;
        public uint Samples, Quality, Usage, Buffers;
        public nint Window;
        public int Windowed;
        public uint SwapEffect, Flags;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk,
        in SwapChainDescription description, out nint chain, out nint device, nint level, out nint context);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string? name, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "The game's frames no longer wait for the display: its full frame rate with the screen locked or off too.")]
    private static partial void LogInstalled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The game's frames stay tied to the display: {Reason}. With the screen locked or off it is slow.")]
    private static partial void LogFailed(ILogger logger, string reason);
}
