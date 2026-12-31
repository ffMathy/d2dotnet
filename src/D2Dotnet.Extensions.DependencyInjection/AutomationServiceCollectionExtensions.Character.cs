using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 69 (step 21) of the architecture's migration: the character and the panels, as the SampleBot's Bot.Core.cs and
// Bot.Character.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    private static IServiceCollection AddCharacterAndPanels(this IServiceCollection services)
    {
        // The profile of each class (the built-in ones, and those registered to replace them), and the game the character is in: its
        // scope (opened after each entry) and the profile the character plays with.
        services.AddCharacterProfiles();
        services.TryAddSingleton(sp => new CurrentGame(sp.GetService<GameScopeFactory>(), sp.Get<GameReader>(), sp.Get<ICharacterProfileProvider>(),
            sp.ReadCharacter(), sp.Log<CurrentGame>()));

        // What the bot thinks of items (stage 39: the library's GearEvaluator; stage 40: the build's skills and the attack
        // skills from the class's profile). (Its difficulty and runeword bases are set when an act's map is generated.)
        // (The threats are asked on first use: they know their monsters and potions, which know their gear.)
        services.TryAddSingleton(sp => new ResistNeeds(sp.Get<GameDatabase>(), sp.Get<IThreatAssessment>(), sp.Get<IActMap>(), sp.Log<ResistNeeds>())
        {
            Scheduler = sp.GetService<TaskScheduler>() ?? TaskScheduler.Default,
        });
        services.TryAddSingleton(sp =>
        {
            var needs = sp.Late<ResistNeeds>();
            var gear = GearEvaluator.FromProfiles(sp.Get<GameDatabase>(), sp.Get<ICharacterProfileProvider>(), new GearStrengthGoal(sp.Log<GearStrengthGoal>()));
            gear.ResistWorthOf = character => needs.Value.For(character);
            gear.ResistWorthKnown = character => needs.Value.IsKnownFor(character);
            var outfits = sp.Late<OutfitPlanner>();
            gear.CharmsHoldingUp = (character, items) => outfits.Value.CharmsHoldingUp(character, items);
            return gear;
        });
        services.TryAddRole<IItemEvaluator, GearEvaluator>();

        // The best whole outfit of all there is, and what a new piece would add to it.
        services.TryAddSingleton(sp => new OutfitPlanner(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(), sp.Get<ICharacterProfileProvider>(), sp.ReadCharacter(),
            sp.Get<IGameClock>().Time) 
        {
            Refusals = new RefusedGear(),
            Parked = (player, items) => sp.Get<D2Dotnet.Automation.Town.StashService>().ParkedOf(player, items),
        });
        services.TryAddRole<IOutfits, OutfitPlanner>();

        // The runewords their runes make, and the bases for them (stage 39).
        services.TryAddSingleton(sp => new RunewordPlanner(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(), sp.Get<KnownSockets>(),
            sp.ReadCharacter(), sp.Get<IGameClock>().Time, sp.Log<RunewordPlanner>()) 
        {
            Outfits = sp.Get<OutfitPlanner>(), Rewards = sp.Get<WaitingRewards>(),
            MercenaryStaysDead = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().StaysDeadForNow(),
            PlannedMercenary = () => D2Dotnet.Automation.Town.MercenaryService.HirelingOf(sp.Get<ICharacterProfileProvider>().For(sp.ReadCharacter()().Class).Mercenary.For(sp.Get<GearEvaluator>().Difficulty)),
        });
        services.TryAddRole<ICountessTargets, RunewordPlanner>();
        services.TryAddRole<ISocketBases, RunewordPlanner>();

        // The crafts of the cube worth making.
        services.TryAddSingleton(sp => new CraftPlanner(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(), sp.Get<OutfitPlanner>(), sp.Get<RunewordPlanner>(),
            sp.ReadCharacter(), sp.Log<CraftPlanner>())
        {
            Scheduler = sp.GetService<TaskScheduler>() ?? TaskScheduler.Default,
        });

        // The plain item Charsi's imbue is for, while it waits.
        services.TryAddSingleton<IImbueBases>(sp => new ImbueBases(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(), sp.ReadCharacter()));

        // The skill hotkeys, bound through the game's memory (stage 20); without the hook nothing is bound.
        services.TryAddSingleton(sp => new SkillHotkeys(sp.Get<GameReader>(), sp.GetService<IProcessMemoryWriter>(), sp.ReadCharacter(), sp.Get<IGameClock>(),
            sp.Get<PanelCloser>().ClosePanels, sp.Get<KeyBindingsCache>().Refresh, sp.Failed(), sp.Log<SkillHotkeys>())
        {
            OnLeft = skill => sp.Get<CurrentGame>().Profile.OnLeft(skill),
        });
        services.TryAddRole<ISkillHotkeys, SkillHotkeys>();

        // Selects skills by their hotkeys and casts them (stage 20).
        services.TryAddSingleton(sp => new SkillCaster(sp.Get<IGameInput>(), sp.ReadKeys(), sp.ReadCharacter(), sp.Get<IGameClock>()));
        services.TryAddRole<ISkillCaster, SkillCaster>();

        // Binds the skills the character casts to the hotkeys, again after each game entered and when a key did not select its skill.
        services.TryAddSingleton(sp =>
        {
            var game = sp.Get<CurrentGame>();
            return new SkillKeyBinder(sp.Get<ISkillHotkeys>(), sp.Get<KeyBindingsCache>(), () => game.Profile, sp.Get<IMovement>, sp.Get<TimeProvider>(),
                sp.Log<SkillKeyBinder>()) { Player = sp.ReadCharacter() };
        });

        // The panels (stages 21 and 22), all clicked through the one GameUi; whoever needs clicks of its own (a town visit)
        // asks the Func<GameUi> for another: all one keeps is the window's calibration, read on its first use.
        services.TryAddSingleton(HdLayout.Default);
        services.TryAddSingleton(StashLayout.Empty); // (The install's stacking slots, StashLayout.From, are the host's to register.)
        services.TryAddSingleton<Func<GameUi>>(sp => () => NewUi(sp));
        services.TryAddSingleton(NewUi);
        services.TryAddSingleton(sp => new InventoryPanel(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<IGameClock>(), sp.Get<HdLayout>()));
        services.TryAddSingleton(sp => new StashPanel(sp.Get<GameUi>(), sp.Get<IGameClock>(), sp.Get<StashLayout>(), sp.Get<HdLayout>()));
        services.TryAddSingleton(sp => new GoldDialog(sp.Get<GameUi>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<HdLayout>()));
        services.TryAddSingleton(sp => new NpcDialog(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.ReadCharacter(), sp.Get<IGameClock>(), sp.Get<LearnedClicks>(),
            sp.Late<INpcDialogOpener>(), sp.Get<IScreenAim>(), sp.Log<NpcDialog>()));
        services.TryAddSingleton<PurchasePace>();
        services.TryAddSingleton(sp => NewVendorPanel(sp, sp.Get<GameUi>()));
        // The shop clicked through a caller's own panels' clicks (a town visit's), or the one above for the one GameUi.
        services.TryAddSingleton<Func<GameUi, VendorPanel>>(sp =>
        {
            var (ui, vendor) = (sp.Get<GameUi>(), sp.Get<VendorPanel>());
            return on => ReferenceEquals(on, ui) ? vendor : NewVendorPanel(sp, on);
        });
        services.TryAddSingleton(sp => new WaypointPanel(sp.Get<GameUi>(), sp.Get<IGameInput>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<HdLayout>()));
        services.TryAddRole<IWaypointMenu, WaypointPanel>();
        services.TryAddSingleton(sp => new ImbuePanel(sp.Get<GameUi>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<HdLayout>()));
        services.TryAddSingleton(sp => new CubePanel(sp.Get<GameUi>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<HdLayout>()));

        // Their points spent by the plan of their profile (stage 69, step 17), through the clicks of the run's preparation (the
        // old QuestRunner's own), which reads the books through them too.
        services.TryAddSingleton(sp => new RunPanels(NewUi(sp)));
        services.TryAddSingleton(sp =>
        {
            var game = sp.Get<CurrentGame>();
            return new PointSpender(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(),
                sp.Get<QuestProgress>(), () => game.Profile, sp.Get<RunPanels>().Ui)
                { Outfits = sp.Get<IOutfits>(), Logger = sp.Log<PointSpender>(), Keys = sp.Get<SkillKeyBinder>() };
        });
        services.TryAddRole<IPointSpender, PointSpender>();
        return services;
    }

    // A new set of the game's panels' clicks (was Bot.NewUi).
    private static GameUi NewUi(IServiceProvider sp) => new(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameInput>(), sp.Get<IClientArea>(), sp.ReadCharacter(),
        sp.ReadKeys(), sp.Get<IGameClock>(), sp.Failed(), sp.Get<HdLayout>(), sp.Log<GameUi>());

    private static VendorPanel NewVendorPanel(IServiceProvider sp, GameUi ui) =>
        new(sp.Get<GameReader>(), ui, sp.Get<NpcDialog>(), sp.Get<IGameClock>(), sp.Get<HdLayout>(), sp.Log<VendorPanel>()) { Pace = sp.Get<PurchasePace>() };

    /// <summary>The panels' clicks of the run's preparation: the points spent and the books read through one calibration.</summary>
    /// <param name="Ui">The clicks.</param>
    private sealed record RunPanels(GameUi Ui);
}
