using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>
/// Stage 26 of the architecture's migration: the corpse (CorpseGuard moved into <see cref="CorpseRecovery"/>), its pickup around
/// a new game (<see cref="CorpsePickupHandler"/>, out of GameSession.NewGame), the way back to life and the corpse at the
/// start of a run (<see cref="DeathRecovery"/>), and the order of the new game's handlers.
/// </summary>
public sealed class CorpseAndDeathTests
{
    private static (FakeGame Game, RecordedDeath Legacy, FakeClock Clock, CorpseRecovery Corpses) Make()
    {
        var game = new FakeGame();
        var legacy = new RecordedDeath(game);
        var clock = new FakeClock();
        return (game, legacy, clock, new CorpseRecovery(game.Reader, clock, new Lazy<ICorpsePickup>(legacy), legacy.Proof));
    }

    [Fact]
    public void A_death_marks_the_corpse_once()
    {
        var (game, _, _, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword), FakeGame.Worn(ItemQuality.Magic, ItemId.Cap)] };
        corpses.RememberGear();
        corpses.Died(AreaId.BlackMarsh);
        Assert.True(corpses.Pending);
        var described = corpses.PendingDescription;
        Assert.EndsWith(" in BlackMarsh", described);
        corpses.Died(AreaId.TamoeHighland);
        Assert.Equal(described, corpses.PendingDescription);
    }

    [Fact]
    public async Task Naked_or_dead_is_no_gear_to_remember()
    {
        var (game, legacy, _, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword)] };
        corpses.RememberGear();
        game.Inventory = new Inventory();
        corpses.RememberGear();
        game.Player = FakeGame.Dead(AreaId.RogueEncampment);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.Cap)] };
        corpses.RememberGear();
        corpses.Died(AreaId.RogueEncampment);
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        await corpses.PickedUpAsync();
        Assert.Contains("does not wear Normal ShortSword again", Assert.Single(legacy.Calls));
    }

    // (Its corpse from before the start: nothing told of it but what the character does not wear.)
    [Fact]
    public void A_bot_started_with_a_corpse_waiting_sees_it_by_the_character_who_wears_nothing()
    {
        var (game, _, _, corpses) = Make();
        Assert.False(corpses.Pending); // (no game read yet)
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        Assert.False(corpses.Pending); // (nor their things)
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.Cap) with { Location = ItemLocation.Stash }] };
        Assert.True(corpses.Pending);
        corpses.ForgetPending();
        Assert.False(corpses.Pending);

        var (dressed, _, _, none) = Make();
        dressed.Player = FakeGame.Alive(AreaId.RogueEncampment);
        dressed.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.Cap)] };
        Assert.False(none.Pending);
    }

    [Fact]
    public async Task A_pickup_with_all_the_gear_back_clears_the_marker()
    {
        var (game, legacy, _, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword)] };
        corpses.RememberGear();
        corpses.Died(AreaId.BlackMarsh);
        await corpses.PickedUpAsync();
        Assert.False(corpses.Pending);
        Assert.Empty(legacy.Calls);
    }

    [Fact]
    public void What_is_left_on_the_corpse_waits_for_room_only_once_the_character_wears_the_rest_and_the_bag_is_full()
    {
        var worn = FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword);
        // A bag of 10 by 4 full of 1 by 4 things: nothing more goes in.
        Item[] full = [.. Enumerable.Range(0, 10).Select(x => new Item
        {
            Id = new UnitId((uint)(100 + x)), Class = ItemId.ShortStaff, Location = ItemLocation.Inventory, Position = new Point(x, 0),
            Info = new D2Dotnet.Data.ItemInfo(ItemId.ShortStaff, D2Dotnet.Data.ItemKind.Weapon, "Short Staff", "", "sst", "", "", "", "staf", 1, 4, 0, 0),
        })];
        Assert.True(CorpsePickup.NoRoomForTheRest([worn, .. full]));
        // A bag with room, or a character still naked: the click did not take, and goes again.
        Assert.False(CorpsePickup.NoRoomForTheRest([worn]));
        Assert.False(CorpsePickup.NoRoomForTheRest(full));
    }

    [Fact]
    public async Task A_pickup_missing_gear_is_a_failure()
    {
        var (game, legacy, _, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Magic, ItemId.Cap), FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword)] };
        corpses.RememberGear();
        corpses.Died(AreaId.BlackMarsh);
        game.Inventory = new Inventory { Items = [FakeGame.Worn(ItemQuality.Normal, ItemId.ShortSword)] };
        await corpses.PickedUpAsync();
        // (A failure is the trail's: logged, and pictured with no trail running.)
        Assert.Equal(["screenshot: The corpse is picked up, but the character does not wear Magic Cap again (worn now: Normal ShortSword)."], legacy.Calls);
        Assert.False(corpses.Pending);
    }

    [Fact]
    public async Task A_new_game_picks_up_their_corpse_before_leaving_and_after_entering()
    {
        var (game, legacy, _, corpses) = Make();
        var handler = new CorpsePickupHandler(corpses, game.Reader, new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(legacy));
        var newGame = new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal);

        // Before leaving: only alive, in town, with the corpse there.
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.Players.Add(FakeGame.Corpse());
        await handler.BeforeLeavingAsync(newGame);
        Assert.Empty(legacy.Calls);
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        await handler.BeforeLeavingAsync(newGame);
        Assert.Equal(["pick up"], legacy.Calls);

        // After entering: a corpse here, or one marked.
        legacy.Calls.Clear();
        game.Players.Clear();
        await handler.AfterEnteringAsync(newGame);
        Assert.Empty(legacy.Calls);
        corpses.Died(AreaId.BlackMarsh);
        await handler.AfterEnteringAsync(newGame);
        Assert.Equal(["pick up"], legacy.Calls);
    }

    [Fact]
    public async Task A_start_from_the_character_selection_does_not_look_for_the_corpse()
    {
        var (game, legacy, _, corpses) = Make();
        var handler = new CorpsePickupHandler(corpses, game.Reader, new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(legacy));
        var fromSelection = new GameLifecycleContext(GameEntryKind.FromCharacterSelection, Difficulty.Nightmare);
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        game.Players.Add(FakeGame.Corpse());
        corpses.Died(AreaId.BlackMarsh);
        await handler.BeforeLeavingAsync(fromSelection);
        await handler.AfterEnteringAsync(fromSelection);
        Assert.Empty(legacy.Calls);
    }

    private static DeathRecovery Death(FakeGame game, KeptInput input, FakeClock clock, DeathGuard guard, CorpseRecovery corpses, RecordedDeath legacy, D2Dotnet.Automation.Session.INewGames? games = null) =>
        new(game.Reader, input, clock, new FakeTransitions { OnArea = legacy.WaitForArea }, guard, corpses, () => games ?? throw new InvalidOperationException("No new game in this test."),
            legacy.Player, new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(legacy), RecordingBus.Over(legacy), game.Scenes(), legacy,
            legacy.Proof);

    [Fact]
    public async Task Back_to_life_by_Esc_with_the_death_guard_suspended_meanwhile()
    {
        var (game, legacy, clock, corpses) = Make();
        var guard = new DeathGuard(new AutomationEventBus());
        var input = new KeptInput();
        var suspendedAtEsc = new List<bool>();
        var presses = 0;
        input.OnKey = key =>
        {
            suspendedAtEsc.Add(guard.Suspended);
            if (key == VirtualKeys.Escape && ++presses == 2)
                game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        };
        game.Player = FakeGame.Dead(AreaId.BlackMarsh);
        Assert.True((await Death(game, input, clock, guard, corpses, legacy).ComeBackAsync()));
        Assert.Equal([VirtualKeys.Escape, VirtualKeys.Escape], input.Keys);
        Assert.Equal([true, true], suspendedAtEsc);
        Assert.False(guard.Suspended);
        Assert.True(corpses.Pending);
        Assert.EndsWith(" in BlackMarsh", corpses.PendingDescription);
    }

    [Fact]
    public async Task A_cancelled_come_back_ends_at_its_first_wait_with_the_death_guard_on_again()
    {
        // (Stage 62: the Esc's waits awaited with a token; the guard's suspension given back in the finally, as before.)
        var (game, legacy, clock, corpses) = Make();
        var guard = new DeathGuard(new AutomationEventBus());
        var input = new KeptInput();
        game.Player = FakeGame.Dead(AreaId.BlackMarsh);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Death(game, input, clock, guard, corpses, legacy).ComeBackAsync(source.Token));
        Assert.Equal([VirtualKeys.Escape], input.Keys);
        Assert.Equal(["ComeBackFromDeath"], clock.Waits);
        Assert.False(guard.Suspended);
    }

    [Fact]
    public async Task Esc_is_pressed_for_thirty_seconds_at_most()
    {
        var (game, legacy, clock, corpses) = Make();
        var input = new KeptInput();
        game.Player = FakeGame.Dead(AreaId.BlackMarsh);
        Assert.False((await Death(game, input, clock, new DeathGuard(new AutomationEventBus()), corpses, legacy).ComeBackAsync()));
        Assert.Equal(20, input.Keys.Count);
    }

    [Fact]
    public async Task The_wait_before_the_start_holds_the_death_guard_and_gives_it_back()
    {
        var (game, legacy, clock, corpses) = Make();
        var guard = new DeathGuard(new AutomationEventBus());
        game.Player = FakeGame.Dead(AreaId.BlackMarsh);
        var death = Death(game, new KeptInput(), clock, guard, corpses, legacy);
        var held = new List<bool>();
        clock.OnWait = () => held.Add(guard.Suspended);
        await death.WaitToStartAsync(TimeSpan.FromSeconds(3));
        Assert.Equal([true], held);
        Assert.False(guard.Suspended);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => death.WaitToStartAsync(TimeSpan.FromSeconds(3), source.Token));
        Assert.False(guard.Suspended);
    }

    [Fact]
    public async Task Nothing_to_recover_at_the_start_starts_no_new_game()
    {
        var (game, legacy, clock, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        await Death(game, new KeptInput(), clock, new DeathGuard(new AutomationEventBus()), corpses, legacy).RecoverAtStartAsync();
        Assert.Empty(legacy.Calls);
    }

    [Fact]
    public async Task A_corpse_in_town_at_the_start_is_picked_up_there()
    {
        var (game, legacy, clock, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        game.Players.Add(FakeGame.Corpse());
        legacy.OnPickUp = () => game.Players.Clear();
        await Death(game, new KeptInput(), clock, new DeathGuard(new AutomationEventBus()), corpses, legacy).RecoverAtStartAsync();
        Assert.Equal(["pick up"], legacy.Calls);
    }

    // (Osmund's corpse in the Dark Wood, read in town just after coming back to life: "its gear is lost", run3896, 23 December 2026.)
    [Fact]
    public async Task A_marked_corpse_that_was_not_the_one_read_in_town_is_brought_by_a_new_game()
    {
        var (game, legacy, clock, corpses) = Make();
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        corpses.Died(AreaId.DarkWood);
        game.Players.Add(FakeGame.Corpse());
        legacy.OnPickUp = () => game.Players.Clear();
        await Death(game, new KeptInput(), clock, new DeathGuard(new AutomationEventBus()), corpses, legacy, new NewGames(legacy.Calls)).RecoverAtStartAsync();
        Assert.Equal(["pick up", "new game"], legacy.Calls.Take(2));
    }

    private sealed class NewGames(List<string> calls) : D2Dotnet.Automation.Session.INewGames
    {
        public Task NewGameAsync(Difficulty? difficulty = null, CancellationToken cancellationToken = default)
        {
            calls.Add("new game");
            return Task.CompletedTask;
        }

        public Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Handler(int order, List<string> calls, string name) : IGameLifecycleHandler
    {
        public int Order => order;

        public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
        {
            BeforeLeaving(context);
            return default;
        }

        public void BeforeLeaving(GameLifecycleContext context) => calls.Add($"{name} before");

        public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
        {
            AfterEntering(context);
            return default;
        }

        public void AfterEntering(GameLifecycleContext context) => calls.Add($"{name} after");
    }

    [Fact]
    public void The_new_games_handlers_run_by_their_order_registered_order_breaking_ties()
    {
        var (game, legacy, clock, corpses) = Make();
        var calls = new List<string>();
        var input = new KeptInput();
        var death = Death(game, input, clock, new DeathGuard(new AutomationEventBus()), corpses, legacy);
        var entry = new GameEntry(game.Reader, input, new Area(), clock, new ChosenDifficulties(Path.GetTempPath()));
        Handler corpse = new(200, calls, "corpse"), keys = new(100, calls, "keys"), late = new(200, calls, "late"), portal = new(0, calls, "portal");
        var session = new GameSessionManager(entry, game.Reader, input, clock, new FakeTransitions(), death, new Lazy<D2Dotnet.Automation.Steps.Panels.INpcDialogOpener>(new NoDialogs()), [corpse, keys, late, portal],
            new D2Dotnet.Automation.Steps.Panels.PanelCloser(game.Reader, input, clock),
            RecordingBus.Of(_ => throw new InvalidOperationException("No healing here.")), _ => { });
        Assert.Equal<IGameLifecycleHandler>([portal, keys, corpse, late], session.Handlers);
    }

    // (124 life, Save and Exit clicked, the closing game read with no life, "Died in FlayerJungle", and the bot stopped: run4448 18:13:22, 29 December 2026.)
    [Fact]
    public async Task A_game_being_left_is_not_judged_for_a_death_by_the_heartbeat()
    {
        var (game, legacy, clock, corpses) = Make();
        var input = new KeptInput();
        var guard = new DeathGuard(new AutomationEventBus());
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        var heldAtTheMenu = new List<bool>();
        input.OnKey = _ =>
        {
            heldAtTheMenu.Add(guard.Suspended);
            game.Player = null; // (out of the game)
        };
        var session = new GameSessionManager(new GameEntry(game.Reader, input, new Area(), clock, new ChosenDifficulties(Path.GetTempPath())), game.Reader, input, clock,
            new FakeTransitions(), Death(game, input, clock, guard, corpses, legacy), new Lazy<D2Dotnet.Automation.Steps.Panels.INpcDialogOpener>(new NoDialogs()), [],
            new D2Dotnet.Automation.Steps.Panels.PanelCloser(game.Reader, input, clock),
            RecordingBus.Of(_ => throw new InvalidOperationException("No healing here.")), _ => { });

        await session.SaveAndExitAsync();

        Assert.NotEmpty(heldAtTheMenu);
        Assert.DoesNotContain(false, heldAtTheMenu);
        Assert.False(guard.Suspended);
    }

    [Fact]
    public async Task Play_is_clicked_in_the_middle_of_the_screen_first()
    {
        var (game, _, clock, _) = Make();
        game.Player = null;
        game.Widgets.Add("CharacterSelectPanel");
        var input = new KeptInput();
        input.OnClick = at =>
        {
            if (at.Y > 1800 && at.X is > 1630 and < 2210)
                game.Widgets.Add("CharacterDifficultyModal");
            else
                game.Widgets.Remove("CharacterDifficultyModal");
        };
        await new GameEntry(game.Reader, input, new Area(), clock, new ChosenDifficulties(Path.GetTempPath())).PlayAsync(Difficulty.Nightmare);
        Assert.Equal([(1920, 1935), (1888, 1041)], input.Clicks);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1500)]
    public async Task The_wait_for_a_load_ends_with_the_loading_screen_once_one_was_seen(bool seen, int settle)
    {
        var (game, _, clock, _) = Make();
        game.Player = FakeGame.Alive(AreaId.RogueEncampment);
        var reads = 0;
        game.ReadMenus = () => new OpenMenus { LoadingScreen = seen && reads++ < 2 };
        var start = clock.Time.GetUtcNow();
        await new GameEntry(game.Reader, new KeptInput(), new Area(), clock, new ChosenDifficulties(Path.GetTempPath())).WaitForLoadAsync("test");
        // (One poll of 25 ms with the loading screen up: it was a 250 ms tick.)
        Assert.Equal(settle + (seen ? 25 : 0), (clock.Time.GetUtcNow() - start).TotalMilliseconds);
    }

    private sealed class Area : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);
    }

    // (Stage 69, step 6: was NoSession, the ILegacySession seam's fake; the new-game path closes a dialog through the opener.)
    private sealed class NoDialogs : D2Dotnet.Automation.Steps.Panels.INpcDialogOpener
    {
        public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task CloseDialogAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
