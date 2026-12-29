using D2Dotnet.Automation.World;

namespace D2Dotnet.Overlay;

// Stage 68 of the architecture's migration: Overlay.Start of the SampleBot (its thread, STA, off the bot's flow), with the frame's
// parts asked of the contributors instead of the statics and Funcs.

/// <summary>
/// The overlay: shows a <see cref="LayeredOverlayWindow"/> over the game window, on a thread of its own, and makes each of
/// its frames: the game read afresh (<see cref="IGameState.Invalidate"/>), then each <see cref="IOverlayContributor"/>'s
/// part of the scene (a contributor that throws, a read while the game loads, leaves its part out of that frame).
/// </summary>
public sealed class OverlayHost
{
    private readonly IReadOnlyList<IOverlayContributor> _contributors;
    private readonly IGameState _state;
    private readonly OverlayImageStore _images;
    private readonly TimeProvider _time;
    private readonly LoadWatch _loads = new();

    /// <summary>
    /// The overlay of <paramref name="contributors"/>, over <paramref name="state"/> (the overlay's own: each frame
    /// invalidates it), its last frame kept in <paramref name="images"/>.
    /// </summary>
    public OverlayHost(IEnumerable<IOverlayContributor> contributors, IGameState state, OverlayImageStore images, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(contributors);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(images);
        (_contributors, _state, _images, _time) = ([.. contributors], state, images, time ?? TimeProvider.System);
    }

    /// <summary>The contributors, in the order they fill a frame.</summary>
    public IReadOnlyList<IOverlayContributor> Contributors => _contributors;

    /// <summary>The game's own pictures of its panels, for the item view; null: plain frames.</summary>
    internal Data.InterfaceArt? Art { get; init; }

    /// <summary>One frame's scene: the game read afresh, each contributor's part filled; an empty one, not shown, while the game loads or no character is in a game.</summary>
    public OverlayScene Compose()
    {
        _state.Invalidate();
        var scene = new OverlayScene { Now = _time.GetUtcNow().UtcDateTime };
        var context = new OverlayContext(_state, scene);
        // (The user, 28 December 2026: "When the game is loading, the UI should hide itself.")
        if (IsLoading(context))
        {
            scene.Loading = true;
            return scene;
        }

        foreach (var contributor in _contributors)
        {
            try
            {
                contributor.Contribute(context);
            }
            catch (Exception error) when (error is not AutomationInterruptedException || error is NotInGameException)
            {
                // (A read while the game loads or is left: none of this part this time.)
            }
        }

        return scene;
    }

    private bool IsLoading(OverlayContext context)
    {
        Point? at = null;
        AreaId? area = null;
        var flag = true;
        try
        {
            (at, area) = (context.Player?.Position, context.Player?.Area);
            flag = at is null || _state.Menus.LoadingScreen;
        }
        catch (Exception error) when (error is not AutomationInterruptedException || error is NotInGameException)
        {
            // (Nothing to be read: the game loads.)
        }

        return _loads.IsLoading(flag, area, at, context.Now);
    }

    /// <summary>
    /// Shows the overlay over the game window <paramref name="gameWindow"/> (on a thread of its own), in the game's own
    /// fonts when given: the text font (Formal436BT, data/hd/ui/fonts/formal436bt.ttf) and the title font (Exocet,
    /// exocetblizzardot-medium.otf). It closes with the game window. The user's pointer, which the game hides, is shown over
    /// the game by a window of its own (<see cref="PointerWindow"/>).
    /// </summary>
    public void Start(nint gameWindow, byte[]? textFont = null, byte[]? titleFont = null)
    {
        Show("Overlay", () =>
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            using var renderer = new OverlayRenderer(textFont, titleFont) { Art = Art };
            System.Windows.Forms.Application.Run(new LayeredOverlayWindow(gameWindow, Compose, renderer, _images, _time));
        });
        // (Ahead of the other threads: a move takes it a tenth of a millisecond, and on a busy machine 95 % of the moves were
        // shown within 1 to 3 ms so, within 2 to 13 ms without.)
        Show("Overlay pointer", () => PointerWindow.Run(gameWindow, Art, _time), ThreadPriority.Highest);
    }

    private static void Show(string name, ThreadStart run, ThreadPriority priority = ThreadPriority.Normal)
    {
        var thread = new Thread(run) { IsBackground = true, Name = name, Priority = priority };
        thread.SetApartmentState(ApartmentState.STA);
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }
}
