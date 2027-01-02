using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// A runeword its wearer has already is not wanted again (2026-12-14: Hearth in a Crown on the mercenary's head, and Countess
/// runs for an Io for another in a Bone Visage, +50, about 16 runs).
/// </summary>
public sealed class RunewordsMadeTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static readonly ItemId[] Hearth = [ItemId.ShaelRune, ItemId.IoRune, ItemId.ThulRune];
    private static readonly ItemId[] Spirit = [ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune];

    [GoldenTheory]
    [InlineData(ItemLocation.Mercenary)]
    [InlineData(ItemLocation.Inventory)]
    [InlineData(ItemLocation.Stash)]
    [InlineData(ItemLocation.SharedStash)]
    public void The_mercenarys_Hearth_is_not_made_again_worn_or_lying_ready(ItemLocation where)
    {
        // (Too weak for a Crown themselves, the 40 points the character may put in included: what is planned is their alone.)
        var character = Character(CharacterClass.Sorceress, 65, 10);
        var (planner, game) = Planner(character, Hearth);
        game.Monsters = [Guard];
        Assert.Contains(planner.Wanted(), p => p.Runeword.Name == "Hearth" && p.ForMercenary);
        Assert.Equal("Hearth", planner.BestFor(Base("crn", 3))?.Runeword.Name);

        var (after, then) = Planner(character, Hearth, Made("Hearth", "crn", 3, GemSlot.Helm) with { Location = where });
        then.Monsters = [Guard];
        Assert.DoesNotContain(after.Wanted(), p => p.Runeword.Name == "Hearth" && p.ForMercenary);
        Assert.Null(after.BestFor(Base("crn", 3)));
        Assert.False(after.IsWorthyBase(Base("bhm", 3) with { Location = ItemLocation.Ground }));
    }

    // (Run4257 13:55:36, 27 December 2026: a Voulge's Insight in Hell, and 80 of its runes in the stash.)
    [GoldenTheory]
    [InlineData(ItemLocation.Mercenary, "7vo", true)]
    [InlineData(ItemLocation.Mercenary, "vou", false)] // the same base
    [InlineData(ItemLocation.Mercenary, "scy", false)] // hardly better
    [InlineData(ItemLocation.Stash, "7vo", false)] // one lies ready for them
    public void The_mercenarys_Insight_is_made_again_in_a_much_better_polearm_only(ItemLocation where, string code, bool again)
    {
        var insight = Data.Runewords.First(r => r.Name == "Insight");
        var (planner, game) = Planner(Character(CharacterClass.Sorceress, 76, 10), [.. insight.Runes], Made("Insight", "vou", 4, GemSlot.Weapon) with { Location = where });
        game.Monsters = [Guard with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 76), new Stat(StatId.Strength, 230), new Stat(StatId.Dexterity, 130)]) }];
        Assert.Equal(again ? "Insight" : null, planner.BestFor(Base(code, 4)) is { ForMercenary: true, Runeword.Name: "Insight" } plan ? plan.Runeword.Name : null);

        // And never farmed for.
        (planner, game) = Planner(Character(CharacterClass.Sorceress, 76, 10), [.. insight.Runes.Skip(1)], Made("Insight", "vou", 4, GemSlot.Weapon) with { Location = where });
        game.Monsters = [Guard];
        Assert.NotEqual("Insight", planner.CountessTarget(Difficulty.Nightmare, 30)?.Plan.Runeword.Name);
    }

    [GoldenFact]
    public void Their_Hearth_is_not_theirs_each_is_asked_by_itself()
    {
        var (planner, game) = Planner(Character(CharacterClass.Sorceress, 65, 85), Hearth, Made("Hearth", "crn", 3, GemSlot.Helm) with { Location = ItemLocation.Mercenary });
        game.Monsters = [Guard];
        Assert.True(planner.BestFor(Base("crn", 3)) is { ForMercenary: false, Runeword.Name: "Hearth" });
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void Their_Spirit_is_made_once_but_for_one_that_frees_a_hand_and_one_in_the_other_hand(CharacterClass characterClass)
    {
        var character = Character(characterClass, 65, 200);
        var (sword, _) = Planner(character, Spirit, Made("Spirit", "bsd", 4, GemSlot.Weapon) with { Location = ItemLocation.Equipped });
        Assert.Null(sword.BestFor(Base("crs", 4)));
        Assert.False(sword.BestFor(Base("uit", 4))?.FreesHand ?? true);

        // The Claymore's takes both hands: the Broad Sword's is another goal, and says so; another Claymore's is none.
        var (claymore, _) = Planner(character, Spirit, Made("Spirit", "clm", 4, GemSlot.Weapon) with { Location = ItemLocation.Stash });
        var plan = claymore.BestFor(Base("bsd", 4));
        Assert.True(plan?.FreesHand);
        Assert.Contains("to free a hand", plan!.ToString(), StringComparison.Ordinal);
        Assert.Null(claymore.BestFor(Base("clm", 4)));
    }

    // (Smoke in a Chain Mail on the character and in a Studded Leather on the mercenary, level 79 in Hell, and every better armour left lying: 2 January 2027.)
    [GoldenTheory]
    [InlineData(CharacterClass.Paladin, false, "chn", "uui", true)]
    [InlineData(CharacterClass.Sorceress, false, "chn", "uui", true)]
    [InlineData(CharacterClass.Paladin, false, "chn", "fld", false)] // hardly better
    [InlineData(CharacterClass.Paladin, true, "stu", "uui", true)]
    [InlineData(CharacterClass.Barbarian, true, "stu", "uui", true)]
    [InlineData(CharacterClass.Paladin, true, "uui", "stu", false)]
    public void A_runeword_worn_is_made_again_in_a_clearly_better_base(CharacterClass characterClass, bool mercenary, string wears, string found, bool again)
    {
        ItemId[] smoke = [ItemId.NefRune, ItemId.LumRune];
        // (Where it is for the mercenary, the character has the best of it.)
        Item[] worn = mercenary
            ? [Made("Smoke", "utp", 2, GemSlot.Helm) with { Id = new UnitId(5), Location = ItemLocation.Equipped }, Made("Smoke", wears, 2, GemSlot.Helm) with { Location = ItemLocation.Mercenary }]
            : [Made("Smoke", wears, 2, GemSlot.Helm) with { Location = ItemLocation.Equipped }];
        RunewordPlan? Plan(IReadOnlyList<ItemId> runes, params Item[] more)
        {
            var (planner, game) = Planner(Character(characterClass, 65, 200), runes, [.. worn, .. more]);
            game.Monsters = mercenary ? [Guard] : [];
            return planner.BestFor(Base(found, 2)) is { Runeword.Name: "Smoke" } plan ? plan : null;
        }

        var plan = Plan(smoke);
        Assert.Equal(again, plan is not null);
        Assert.True(plan is null || plan.ForMercenary == mercenary && plan.Gain >= RunewordPlanner.WorthMakingAgain);
        // Only of runes that are there, and not while another lies ready.
        Assert.Null(Plan([ItemId.NefRune]));
        Assert.Null(Plan(smoke, Made("Smoke", found, 2, GemSlot.Helm) with { Id = new UnitId(6), Location = ItemLocation.Stash }));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Paladin, "uui", 2, true)]
    [InlineData(CharacterClass.Necromancer, "uui", 2, true)]
    [InlineData(CharacterClass.Paladin, "uui", 3, false)] // not the sockets it takes
    [InlineData(CharacterClass.Paladin, "fld", 2, false)] // hardly better
    public void A_clearly_better_base_for_a_runeword_worn_waits_for_its_runes(CharacterClass characterClass, string found, int sockets, bool kept)
    {
        var worn = Made("Stealth", "qui", 2, GemSlot.Helm) with { Location = ItemLocation.Equipped };
        var (planner, _) = Planner(Character(characterClass, 65, 200), [ItemId.TalRune], worn);
        var @base = Base(found, sockets) with { Location = ItemLocation.Ground };
        Assert.Null(planner.BestFor(@base));
        Assert.Equal(kept, planner.IsWorthyBase(@base));
        // Its last rune is run for only with the base at hand.
        Assert.NotEqual("Stealth", planner.CountessTarget(Difficulty.Nightmare, 30)?.Plan.Runeword.Name);
        var target = Planner(Character(characterClass, 65, 200), [ItemId.TalRune], worn, @base with { Location = ItemLocation.Stash }).Planner.CountessTarget(Difficulty.Nightmare, 30);
        Assert.True(kept || target?.Plan.Runeword.Name != "Stealth");
    }

    // (A second Long Sword picked up for Spirit, a trip to town for it, with one made and 9 Dexterity short: run4417 10:11:08, 29 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Assassin, 50, false)] // 5 points short of the Long Sword's
    [InlineData(CharacterClass.Sorceress, 50, false)]
    [InlineData(CharacterClass.Sorceress, 50, true, "clm")] // one for both hands, wearable or not, leaves the other goal
    public void A_runeword_made_for_a_few_levels_on_is_not_made_again(CharacterClass characterClass, int strength, bool again, string lies = "lsd")
    {
        var lying = Made("Spirit", lies, 4, GemSlot.Weapon) with { Location = ItemLocation.Inventory };
        Assert.Equal("Spirit", Planner(Character(characterClass, 41, strength), Spirit).Planner.BestFor(Base("bsd", 4))?.Runeword.Name);
        Assert.Equal(again, Planner(Character(characterClass, 41, strength), Spirit, lying).Planner.BestFor(Base("bsd", 4)) is { ForMercenary: false });
    }

    [GoldenFact]
    public void The_Countess_is_not_farmed_for_what_is_worn_nor_for_little_in_many_runs()
    {
        // +50 for an Io, about 16 runs: 63 an hour.
        var hearth = new CountessRunewordPlan(Plan("Hearth", 50), [ItemId.IoRune], 16);
        Assert.Equal(62.5, hearth.GainPerHour, 1);
        Assert.True(hearth.GainPerHour < RunewordPlanner.WorthAnHour);
        Assert.True(new CountessRunewordPlan(Plan("Spirit", 298), [ItemId.AmnRune], 30).GainPerHour > RunewordPlanner.WorthAnHour);

        // Every target given is worth its time, and none is what they wear.
        foreach (var worn in new[] { false, true })
        {
            var (planner, game) = Planner(Character(CharacterClass.Sorceress, 65, 85), [ItemId.ShaelRune, ItemId.ThulRune, .. Spirit],
                worn ? [Made("Hearth", "crn", 3, GemSlot.Helm) with { Location = ItemLocation.Mercenary }] : []);
            game.Monsters = [Guard];
            var target = planner.CountessTarget(Difficulty.Nightmare, 30);
            Assert.True(target is null || target.GainPerHour >= RunewordPlanner.WorthAnHour);
            Assert.True(!worn || target?.Plan.Runeword.Name != "Hearth");
        }
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    public void The_Countess_is_not_farmed_for_a_runeword_that_lies_ready_for_a_few_levels_on(CharacterClass characterClass)
    {
        // Strength for a Broad Sword (48) and not for a Long Sword (55), all of Spirit's runes but the Amn.
        ItemId[] runes = [.. Spirit.Where(r => r != ItemId.AmnRune)];
        var none = Planner(Character(characterClass, 41, 50), runes).Planner.CountessTarget(Difficulty.Nightmare, 30);
        Assert.Equal(("Spirit", false), (none?.Plan.Runeword.Name, none?.Plan.ForMercenary));

        var lying = Made("Spirit", "lsd", 4, GemSlot.Weapon) with { Location = ItemLocation.Stash };
        var target = Planner(Character(characterClass, 41, 50), runes, lying).Planner.CountessTarget(Difficulty.Nightmare, 30);
        Assert.False(target is { Plan.ForMercenary: false } && target.Plan.Base.Info!.Type == "swor");

        // Nor for another weapon, Honor, whose runes are all there but the Amn too.
        ItemId[] more = [.. runes, ItemId.ElRune, ItemId.IthRune, ItemId.TirRune, ItemId.SolRune];
        target = Planner(Character(characterClass, 41, 50), more, lying).Planner.CountessTarget(Difficulty.Nightmare, 30);
        Assert.False(target is { Plan: { ForMercenary: false, Runeword.Name: "Honor" or "Spirit" } });
    }

    [GoldenTheory]
    [InlineData(true, 4, true)]
    [InlineData(true, 3, false)] // (not the sockets Insight takes)
    [InlineData(false, 4, false)] // (no runs are made for it)
    public void A_base_is_kept_for_the_runeword_whose_last_rune_is_hunted(bool hunted, int sockets, bool kept)
    {
        var (planner, game) = Planner(Character(CharacterClass.Sorceress, 65, 50), [ItemId.RalRune, ItemId.TirRune, ItemId.TalRune]);
        game.Monsters = [Guard];
        if (hunted)
            Assert.Equal("Insight", planner.CountessTarget(Difficulty.Nightmare, 30)?.Plan.Runeword.Name);
        var halberd = Base("hal", sockets) with { Location = ItemLocation.Ground };
        Assert.Null(planner.BestFor(halberd)); // (nothing is made in it yet)
        Assert.Equal(kept, planner.IsWorthyBase(halberd));
        Assert.Equal(kept, planner.WantedIn(halberd) is { ForMercenary: true, Runeword.Name: "Insight" });
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Warlock)]
    public void A_rune_the_cube_makes_of_the_others_is_made_and_not_farmed(CharacterClass characterClass)
    {
        // All of Spirit's runes but the Thul, and three Ort to spare: one is made of them.
        ItemId[] lacking = [.. Spirit.Where(r => r != ItemId.ThulRune)];
        var (planner, _) = Planner(Character(characterClass, 41, 50), [.. lacking, ItemId.OrtRune, ItemId.OrtRune, ItemId.OrtRune]);
        var cubed = planner.CubeTarget(30);
        Assert.Equal("Spirit", cubed?.Plan.Runeword.Name);
        Assert.Equal([new CubeUpgrade(ItemId.OrtRune, null, ItemId.ThulRune)], cubed!.Steps);
        Assert.NotEqual("Spirit", planner.CountessTarget(Difficulty.Nightmare, 30)?.Plan.Runeword.Name);

        // Two to spare make none: the Countess has it.
        (planner, _) = Planner(Character(characterClass, 41, 50), [.. lacking, ItemId.OrtRune, ItemId.OrtRune]);
        Assert.Null(planner.CubeTarget(30));
        Assert.Equal([ItemId.ThulRune], planner.CountessTarget(Difficulty.Nightmare, 30)?.Missing);
        Assert.True(planner.IsHunted(ItemId.ThulRune));
        Assert.False(planner.IsHunted(ItemId.TalRune));
    }

    [Fact]
    public void What_a_rune_is_made_of_is_made_first_and_a_gem_must_be_there()
    {
        ItemId[] spirit = [ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune];
        var owned = new Dictionary<ItemId, int> { [ItemId.TalRune] = 1, [ItemId.RalRune] = 6, [ItemId.OrtRune] = 2, [ItemId.AmnRune] = 1 };
        Assert.Equal([ItemId.OrtRune, ItemId.OrtRune, ItemId.ThulRune], CubeRecipes.StepsTo(spirit, owned)!.Select(s => s.Output));
        Assert.Null(CubeRecipes.StepsTo(spirit, owned, kept: r => r == ItemId.RalRune ? 1 : 0));
        Assert.Empty(CubeRecipes.StepsTo([ItemId.TalRune, ItemId.OrtRune], owned)!);

        owned = new Dictionary<ItemId, int> { [ItemId.TalRune] = 1, [ItemId.ThulRune] = 4, [ItemId.OrtRune] = 1 };
        Assert.Null(CubeRecipes.StepsTo(spirit, owned));
        owned[ItemId.ChippedTopaz] = 1;
        Assert.Equal([ItemId.AmnRune], CubeRecipes.StepsTo(spirit, owned)!.Select(s => s.Output));
    }

    [GoldenFact]
    public void An_item_tells_which_runeword_it_is() =>
        Assert.Equal(["Hearth", "Spirit"], new[] { Made("Hearth", "crn", 3, GemSlot.Helm), Made("Spirit", "bsd", 4, GemSlot.Weapon) }
            .Select(i => Data.RunewordCatalog.MadeIn(i)?.Name));

    // (Run4325 07:40:38, 28 December 2026: Delirium's shape on a Druid, every spell refused for half a minute in a fight.)
    [GoldenTheory]
    [InlineData(CharacterClass.Druid)]
    [InlineData(CharacterClass.Amazon)]
    public void A_runeword_that_takes_their_shape_is_not_made_for_one_who_fights_with_skills(CharacterClass characterClass)
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        var planned = Made("Delirium", "crn", 3, GemSlot.Helm);
        Assert.True(gear.TakesTheirShape(planned));
        Assert.True(gear.Score(planned, characterClass) < 0);
        // As the game has it on the one worn.
        Assert.True(gear.TakesTheirShape(new Item { Id = new UnitId(4), Stats = new StatList([new Stat(StatId.SkillOnGetHit, 1, (ushort)(((int)SkillId.DeleriumChange << 6) | 50))]) }));
        Assert.False(gear.TakesTheirShape(Made("Hearth", "crn", 3, GemSlot.Helm)));
        Assert.True(gear.MercenaryScore(planned) > 0);
    }

    // ---- Fixture ----

    private static readonly Monster Guard = new()
    {
        Id = new UnitId(9), Class = MonsterId.Guard,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 64), new Stat(StatId.Strength, 180), new Stat(StatId.Dexterity, 130)]),
    };

    private static MainPlayer Character(CharacterClass characterClass, int level, int strength) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla",
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 50)]),
    };

    private static RunewordPlan Plan(string name, double gain) =>
        new(Data.Runewords.First(r => r.Name == name), Base("crn", 3), gain, ForMercenary: true);

    private static Item Base(string code, int sockets) => RunewordPlanner.Planned(Data.FindItem(code)!, sockets) with
    {
        Id = new UnitId(8), IsSocketed = true, Location = ItemLocation.Inventory,
    };

    private static Item Made(string runeword, string code, int sockets, GemSlot slot) => Data.RunewordCatalog.Simulate(
        Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) is var made
        // (As the game keeps it: the percent on its defense or damage is in those, and no stat to be read.)
        ? made with { Id = new UnitId(3), Stats = new StatList([.. made.Stats.Where(s => s.Id is not (StatId.EnhancedDefense or StatId.EnhancedDamage or StatId.EnhancedDamageMax))]) } : throw new InvalidOperationException();

    // (Insight kept out of a Voulge with four sockets for a Poleaxe not yet found: run4211, 27 December 2026. The planner here plays Nightmare: up to Io.)
    [GoldenTheory]
    [InlineData("Steel", true)]
    [InlineData("Enigma", false)]
    public void Runes_the_Countess_drops_often_are_not_kept_for_a_better_base(string runeword, bool again) =>
        Assert.Equal(again, Planner(Character(CharacterClass.Sorceress, 41, 50), []).Planner.HadAgain(Data.Runewords.First(r => r.Name == runeword)));

    private static (RunewordPlanner Planner, ItemsGame Game) Planner(MainPlayer character, IReadOnlyList<ItemId> runes, params Item[] more)
    {
        var game = new ItemsGame
        {
            Player = character,
            Inventory = new Inventory
            {
                Items = [.. runes.Select((r, n) => new Item { Id = new UnitId(1000 + (uint)n), Class = r, Info = Data.Items.Find(r), Quality = ItemQuality.Normal, Location = ItemLocation.Stash }), .. more],
            },
        };
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        return (new RunewordPlanner(game.Reader, Data, gear, new KnownSockets(), () => game.Player!, new EverLater()), game);
    }
}
