using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's Shop.cs decisions of what to buy (PotionsWanted, ManaMissing,
// Antidotes, Thawings, BeltLayout, Surplus, the rejuvenations carried and wanted, and the numbers SpareHealing, SpareMana,
// MinimumSpareMana, MinKeys and Rejuvenations), moved verbatim with their comments. The caster predicate (Sorceress,
// Necromancer, Warlock: Shop.cs's three copies) became UsesMana here (the profile's since stage 42). The purse is the
// VendorPanel's (carried and stashed), read the same way. Stage 42: UsesMana is their class's profile's, the belt's columns
// its BeltLayout (a boss's special potions taking the last column, a mana column kept) and the spares its SpareHealing
// and SpareMana; the constants below are the numbers the built-in profiles carry.

/// <summary>The default restock plan: their profile's belt layout and potion numbers, by what lies ahead.</summary>
public sealed class ProfileRestockPlan : IRestockPlan, IBeltUse
{
    /// <summary>
    /// How many healing potions to carry in the inventory besides the belt (the built-in profiles' number): none. The character
    /// relies on the belt alone, which every town visit fills (<see cref="BeltNeeds"/>).
    /// </summary>
    public const int SpareHealing = 0;

    /// <summary>
    /// How many mana potions a caster carries in the inventory besides the belt: none, as of healing ones. The built-in
    /// profiles' number.
    /// </summary>
    public const int SpareMana = 0;

    /// <summary>The mana potions a caster carries besides the belt even when the inventory is short of loot room.</summary>
    public const int MinimumSpareMana = 0;

    /// <summary>Keys carried at least: below it a stack is bought (locked chests hold the better loot).</summary>
    public const int MinKeys = 6;

    /// <summary>The rejuvenation potions to carry (no vendor sells them: made in the Horadric Cube).</summary>
    // (A belt column of them: they heal at once, which is what keeps them alive where a potion over time gives a fifth of what
    // the character loses; three were made at most, and waited in the inventory for a place the healing potions had taken.)
    public const int Rejuvenations = 4;

    /// <summary>The most rejuvenations kept however hard the areas are: the belt's column and two inventory rows.</summary>
    public const int MostRejuvenations = 12;

    /// <summary>
    /// The rejuvenations drunk lately (<see cref="PotionDrinker.RejuvenationsDrunkLately"/>); null: the reserve stays
    /// <see cref="Rejuvenations"/>.
    /// </summary>
    // (Where the potions over time cannot keep up, a reserve that heals at once, sized by the pace the character has used them at, for every
    // class: the greater healing potion, the best Act 4's shop sells, gave about 23 a second in the Chaos Sanctuary against 63 to
    // 284 lost (run2735), and the character drank five in 2.5 minutes there and left the game at 33 % with none left, 05:34:51. The cube's
    // recipe, 3 healing, 3 mana and a chipped gem for a rejuvenation (35 %), a standard gem for a full one: cubemain.txt, and
    // windowscentral.com and pcgamer.com's Horadric Cube recipe lists.)
    public Func<int>? DrunkLately { get; init; }

    /// <summary>The reserve to top up in town: four, and as many again as were drunk lately, up to <see cref="MostRejuvenations"/>.</summary>
    public int RejuvenationReserve() => Math.Min(MostRejuvenations, Rejuvenations + (DrunkLately?.Invoke() ?? 0));

    /// <summary>Inventory cells kept free of bought potions for loot.</summary>
    public const int LootRoom = InventoryRoom.LootRoom;

    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly FieldMode _field;
    private readonly ICarriedItems _carried;
    private readonly ICharacterProfileProvider _profiles;

    /// <summary>The plan over what <paramref name="reader"/> reads of them and their quests.</summary>
    /// <param name="reader">The inventory, the belt and the quests.</param>
    /// <param name="player">Them, read afresh at a safe point (was the ILegacyTownServices seam's Player until stage 69, step 14).</param>
    /// <param name="act">The act's map, for its town (was the seam's Town).</param>
    /// <param name="field">The field's mode: gold farming buys no mana potion (was the seam's NoPotions).</param>
    /// <param name="carried">What the character carries: the Horadric Cube (was the seam's HasItem).</param>
    /// <param name="profiles">Their class's profile: the belt, the spares, the caster flag (the built-in ones when null).</param>
    public ProfileRestockPlan(GameReader reader, HeartbeatPlayer player, IActMap act, FieldMode field, ICarriedItems carried,
        ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(carried);
        (_reader, _player, _act, _field, _carried) = (reader, player, act, field, carried);
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    // The town of the act the character is in: the act's first town level (the Traveler's rule, which Bot.Town forwarded to).
    private AreaId Town => _act.Act.Levels.First(l => l.Id.IsTown()).Id;

    // Their profile (the class's, read from them each time: a new character may be of another class).
    private CharacterProfile Profile() => _profiles.For(_player.Player());

    int IRestockPlan.SpareHealing => SpareHealingNow();

    /// <summary>
    /// The healing potions carried in the inventory for the mercenary, while one is with them: a belt column's worth, moved
    /// into the belt as it empties.
    /// </summary>
    // (Their belt was all there was for both of them: in run2783 (2026-12-15) the Chaos Sanctuary emptied it, "0 healing and 0
    // rejuvenations in their belt" at 12:09:20 with their life at 46%, and in run2782 they lay at 41% to 7% from 12:04:07 to theirs
    // death at 12:04:23 unhealed, the belt refilled with 3 at 12:02:20 and 5 of its healing potions given to them since,
    // 2 drunk by them. Every class with a mercenary shares the belt with them the same way.)
    public const int MercenarySpareHealing = 4;

    // Their profile's spares, and their share while the character has a mercenary, dead ones too (their gear still reads as theirs).
    // (Alive only, it sold their share while they lay dead: run2859 (2026-12-16) sold 5 Greater Healing potions in Harrogath at
    // 06:39 while the character farmed the gold to bring them back, and on Baal's waves before it they had died twice with "0 healing
    // and 0 rejuvenations in their belt" to give them.)
    private int SpareHealingNow() => Math.Max(
        Profile().Belt.SpareHealing + (HasMercenary() ? MercenarySpareHealing : 0)
        + (Profile().Style.FightsFromAfar ? 0 : MeleeSpareHealing) + DrySpares(PotionType.Healing), AncientsAhead() ? SpareHealingForTheAncients : 0);

    /// <summary>The healing potions carried beside the belt to the Ancients: three of its columns.</summary>
    // (Nobody leaves their fight for more, they would be whole again. Met with none beside the belt, the bag's last three cells kept free for loot: its eight went in three and a
    // half minutes, half of them to the mercenary, who died for want of the next, and Korlic was left at 17 %; run4274 19:53:50-19:59:23, 27 December 2026.)
    // (Eight of them, four of mana and six rejuvenations were gone after four minutes, sixteen cells of the bag empty, Talic and Madawc dead and Korlic at 23 %; run4279
    // 21:17:51-21:22:17, the same day.)
    public const int SpareHealingForTheAncients = 12;

    /// <summary>The mana potions a build that lives on mana carries beside the belt to the Ancients: two of its columns.</summary>
    public const int SpareManaForTheAncients = 8;

    // For a build whose every attack is paid in mana, while the Ancients are next.
    private int ManaForTheAncients() => UsesMana(_player.Player().Class) && !FightsOnWithoutMana() && AncientsAhead() ? SpareManaForTheAncients : 0;

    // Whether the Ancients are the next quest: the one before theirs is done.
    private bool AncientsAhead() => BossAhead(QuestId.Act5RiteOfPassage, Town == AreaId.Harrogath)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act5BetrayalOfHarrogath).IsGoalMet();

    int IRestockPlan.MinimumSpareHealing => AncientsAhead() ? SpareHealingForTheAncients : 0;

    /// <summary>
    /// The times the character fled lately with a kind of potion all gone (<see cref="PotionDrinker.RanDryLately"/>); null: none counted.
    /// </summary>
    public Func<PotionType, int>? RanDryLately { get; init; }

    /// <summary>The most belt columns' worth of spares added for running dry.</summary>
    // (Two columns of each, on top of the mercenary's and the small pool's spares, filled their bag with 17 potions: a runeword's
    // runes found no room, run3817 20:40-20:45, 21 December 2026.)
    public const int MostDryColumns = 1;

    // A column's worth more for each flight with that kind all gone in the last hour, up to MostDryColumns: the spares sized by
    // what the areas the character fights in take, for every class. (Run3815, 21 December 2026: Kessra, a Trap Assassin of level 14
    // with a belt of two rows, fled Radament's Sewers five times in 15 minutes with "no healing potion left" and their mana
    // potions gone, a bag of room and 25,000 gold, their spares one column of healing for the mercenary.)
    private int DrySpares(PotionType kind) => 4 * Math.Min(MostDryColumns, RanDryLately?.Invoke(kind) ?? 0);

    /// <summary>The healing potions a melee build carries in the inventory besides its belt: a belt column's worth.</summary>
    // (A melee build takes the blows the character keeps away from: a Barbarian at level 19 left Tal Rasha's Tombs 11 times in four runs
    // with "no healing potion left" and a full bag of room, run3690-3693 (2026-12-20), the fights not lost but the belt
    // empty. One column more refills the belt once in the field, as the mercenary's share does.)
    public const int MeleeSpareHealing = 4;

    private bool HasMercenary() =>
        _reader.ReadMonsters().Any(m => m.IsMercenary) || _reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Mercenary);

    int IRestockPlan.SpareMana => Math.Max(ManaForTheAncients(), Profile().Belt.SpareMana
        + (UsesMana(_player.Player().Class) ? SmallPoolSpares() + (TinyPool() ? DrySpares(PotionType.Mana) : SecondDryColumn()) : 0));

    // Dry of mana twice in the last hour with a column more already: a second one, where the bag has the room (the first is in
    // SmallPoolSpares). (Osmund's 192 mana and ten Greater Mana Potions lasted five minutes of the River of Flame and the Chaos Sanctuary:
    // to town for mana at 14:00, 14:11 and 14:16, a minute each, with 60,000 gold; run3920 and run3921, 23 December 2026.)
    private int SecondDryColumn() => RanDryLately?.Invoke(PotionType.Mana) >= 2 ? SmallPoolSpareMana : 0;

    /// <summary>
    /// The mana potions a build that lives on mana carries in the inventory besides its belt while their mana is under
    /// <see cref="SmallPoolMana"/>: a belt column's worth, moved into the belt as it empties.
    /// </summary>
    // (An Amazon at level 15 with 45 mana, them every arrow of the build paid in mana, emptied their two mana columns in one
    // floor of the Halls of the Dead and fought on at 1% mana with plain bolts, a Hollow One given up after 31 s at 97% of
    // its life and the floor left, run3743 23:03-23:04, 20 December 2026. A Sorceress of 200 mana and more never ran dry.)
    public const int SmallPoolSpareMana = 4;

    /// <summary>The mana under which a build that lives on mana carries <see cref="SmallPoolSpareMana"/>.</summary>
    // (100 until Ysmira, a Sorceress of just that much, met Mephisto with one mana potion in the belt and none beside it: ten Fire Balls and
    // two and a half minutes of a bolt at a time; run3994 11:01:42-11:04:15, 24 December 2026. 150 until Ysmira grew to 152 at level 42, lost
    // the spares by it, left town with five mana potions beside nine of healing, and was back for more after one and a half to two minutes of
    // the Flayer Jungle, three times; run4025 20:39:58-20:44:08, the same day. One of 200 never ran dry.)
    public const int SmallPoolMana = 200;

    /// <summary>The mana under which such a build carries twice <see cref="SmallPoolSpareMana"/>: some ten casts, spent on one pack.</summary>
    // (Osmund's 55 mana pay for eleven Teeth, four monsters' worth: out of it at Blood Raven, Rakanishu and Treehead WoodFist one after
    // the other, 15 mana potions drunk in half an hour and none left at any of them; run3894-3899, 23 December 2026.)
    public const int TinyPoolMana = 60;

    /// <summary>The casts of the main attack under which a small pool, when full, counts as a tiny one whatever its mana.</summary>
    // (A skill's cost grows with its points: at level 11 Osmund's 68 mana, over the 60, paid for nine Teeth of 7 each, fewer than the
    // eleven their 55 had; four spares fewer for having grown, and three trips to town for mana in 17 minutes with 10,000 gold in
    // hand, run3901 08:34:53 and run3902 08:44:59, 23 December 2026.)
    public const int TinyPoolCasts = 12;

    /// <summary>How many casts of the main attack a full pool of theirs pays for (null: not asked, or none costs mana).</summary>
    public Func<MainPlayer, int?>? CastsOfAFullPool { get; init; }

    private bool TinyPool() => SmallPool()
        && ((_player.Player().GetStat(StatId.MaxMana) ?? 0) < TinyPoolMana || CastsOfAFullPool?.Invoke(_player.Player()) < TinyPoolCasts);

    // (With the column more for running dry; a tiny pool has it from the start, and its third one, in SpareMana, only where the bag has
    // the room: the bag is loot's too.)
    private int SmallPoolSpares() =>
        TinyPool() ? 2 * SmallPoolSpareMana : (SmallPool() ? SmallPoolSpareMana : 0) + DrySpares(PotionType.Mana);

    private bool SmallPool() => !FightsOnWithoutMana()
        && ((_player.Player().GetStat(StatId.MaxMana) ?? 0) < SmallPoolMana || ManaDrunkLately?.Invoke() >= LivesOnManaPotions);

    /// <summary>The mana potions drunk lately (<see cref="PotionDrinker.ManaDrunkLately"/>); null: not counted.</summary>
    public Func<int>? ManaDrunkLately { get; init; }

    /// <summary>
    /// The mana potions drunk within <see cref="PotionDrinker.ManaPaceWindow"/> from which a build carries a small pool's spares, however
    /// much mana it has: the belt's two mana columns.
    /// </summary>
    // (Osmund's mana grew past 200 at level 43 with a new wand: the four spares were gone, one of them sold at 20:06:58, and the hour of the column
    // for running dry was over 14 s before. 11 mana potions had been drunk in the quarter of an hour before, and by 20:10:51 in the Flayer Jungle two were
    // left; run4113, 25 December 2026. A pool's size does not tell what its casts cost: what is drunk does.)
    public const int LivesOnManaPotions = 8;

    // (A small pool's spares even when the bag is short of loot room: its every attack is paid in mana. Thornwyn, a Druid of 53
    // mana with the Horadric Cube, the staff and four thawing potions in their bag, had room for none, drank the belt's four in
    // half a minute of Tal Rasha's Tomb and fled at 1 % mana, run3861 17:34:54-17:35:44, 22 December 2026. And whatever the
    // pool, the column for having run dry lately: that is what the potions are for, not how much mana there is.)
    int IRestockPlan.MinimumSpareMana => UsesMana(_player.Player().Class) && !FightsOnWithoutMana() ? Math.Max(ManaForTheAncients(), SmallPoolSpares()) : MinimumSpareMana;

    int IRestockPlan.MinKeys => MinKeys;

    int IRestockPlan.Rejuvenations => RejuvenationReserve();

    /// <summary>A caster: their class's profile's <see cref="CharacterProfile.UsesMana"/> (stage 42; was Shop.cs's predicate, a Sorceress, a Necromancer or a Warlock).</summary>
    public bool UsesMana(CharacterClass characterClass) => _profiles.For(characterClass).UsesMana && !Free();

    /// <summary>
    /// Whether every attack the character plays now is free of mana (<see cref="Combat.SkillMana.AttacksForFree"/>): then the belt is all
    /// healing and no mana potion is bought, whatever their build lives on later; null: not asked.
    /// </summary>
    // (Aldren, a Paladin of level 3 with Sacrifice at no mana, spent their 600 gold on five mana potions and had 29 left for
    // healing ones, 30 each; run3940 19:00:48, 23 December 2026.)
    public Func<MainPlayer, bool>? AttacksForFree { get; init; }

    /// <summary>
    /// Whether one of the attacks the character plays now is free of mana (<see cref="Combat.SkillMana.HasFreeAttack"/>): then one
    /// column of mana potions is all they carry, the rest healing; null: not asked.
    /// </summary>
    // (Aldren at level 16, Zeal at 2 mana beside Sacrifice at none: two columns of mana and thirteen more in the bag, the mana at 96 to
    // 100 % all through Tal Rasha's Tomb while the healing ran out, and out of the game at 41 % life; run3954 21:22:58, 23 December 2026.)
    public Func<MainPlayer, bool>? HasFreeAttack { get; init; }

    private bool FightsOnWithoutMana() => HasFreeAttack?.Invoke(_player.Player()) == true;

    private bool Free() => AttacksForFree?.Invoke(_player.Player()) == true;

    /// <summary>
    /// The potions to buy: the belt's free slots, and the spare healing potions to carry in the inventory, for when a
    /// fight empties the belt (a champion pack can); no spares when the inventory is nearly full.
    /// </summary>
    public (int Belt, int Spare) PotionsWanted()
    {
        var inventory = _reader.ReadInventory();
        var room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        // Spares only while LootRoom cells stay free (loot to sell, to wear, to give the mercenary).
        // (Half the loot room, as for mana, and before it: with the loot room whole, the mana spares took the cells and
        // the character went into Nightmare's Dark Wood with no healing potion left, and died to a pack of Brutes.)
        // (Loot is nothing to the Ancients.)
        var free = InventoryRoom.FreeCellsOf(carried) - (AncientsAhead() ? 0 : LootRoom / 2);
        var spare = Math.Max(0, Math.Min(SpareHealingNow() - carried.Count(i => i.IsHealingPotion), free));
        return (Math.Max(0, room), spare);
    }

    /// <summary>A caster with gold for them whose belt holds fewer mana potions than its mana columns take: a reason to shop.</summary>
    public bool ManaMissing() =>
        UsesMana(_player.Player().Class) && !_field.NoPotions
        // (The stash's gold too: what the character carries is stashed after each visit, so a quick visit bought no mana, out of it
        // five times in 18 minutes of Baal's waves.)
        && Purse() >= 500
        && _reader.ReadInventory().Belt.Items.Count(i => i.IsManaPotion) + Carried().Count(i => i.IsManaPotion)
            < BeltLayout().Count(t => t == PotionType.Mana) * _reader.ReadInventory().Belt.Rows + ((IRestockPlan)this).SpareMana;

    /// <summary>
    /// Antidotes carried: 2, or 4 (and a belt column) while a boss whose blows poison is still to be killed in this act and
    /// their poison resistance, less the difficulty's penalty, is below <see cref="AntidoteColumnBelow"/>.
    /// </summary>
    // (With 85 % poison resistance in Normal, the column of antidotes left Sereth one column of healing on the way to
    // Radament: three packs of Burning Dead Archers drove them out in four minutes, the belt back with "3 AntidotePotion" and
    // no healing, run3736 22:09-22:12, 20 December 2026. An antidote cures and adds 50 % poison resistance for 30 s, up to
    // the cap of 75 %, Maxroll "Potions"; at the cap it only shortens what poisons them, which their resistance already does.)
    // (For Andariel once the Tools of the Trade are fetched, the quest before them, as the thawings for Duriel: kept for the whole act, the
    // column left Osmund, a Necromancer of 55 mana, one of two mana potions from level 5 on, and they came to every pack and boss
    // of the act without mana; run3894-3899, 23 December 2026.)
    public int Antidotes() =>
        (BossAhead(QuestId.Act1SistersToTheSlaughter, Town == AreaId.RogueEncampment)
         && _reader.ReadQuests().GetValueOrDefault(QuestId.Act1ToolsOfTheTrade).IsGoalMet()
         || BossAhead(QuestId.Act2RadamentsLair, Town == AreaId.LutGholein)) && Resistance(StatId.PoisonResist) < AntidoteColumnBelow ? 4 : 2;

    /// <summary>Their poison resistance, less the difficulty's penalty, under which a poisoning boss ahead gets a column of antidotes.</summary>
    public const int AntidoteColumnBelow = 50;

    // (Without what an antidote or a thawing potion gives for the while it works: home from Baal's cold mages with one drunk, the character's cold resistance
    // read 37 % and not -13, the thawing potions counted as not wanted, and the rest of their column was drunk empty in town; run4286 00:17:18 and 00:20:54,
    // 28 December 2026.)
    private int Resistance(StatId of)
    {
        var player = _player.Player();
        var drunk = of == StatId.ColdResist && player.HasState(StateId.Thawing) || of == StatId.PoisonResist && player.HasState(StateId.Antidote) ? FromAPotion : 0;
        return (player.GetStat(of) ?? 0) - drunk - GearValue.ResistPenalty(_act.KnownAct?.Difficulty ?? Difficulty.Normal);
    }

    // What an antidote gives of poison resistance and a thawing potion of cold resistance while it works (misc.txt's calc1 of yps and wms).
    private const int FromAPotion = 50;

    /// <summary>
    /// Thawing potions carried: 4 while Duriel is next (Act 2), or Mephisto (Act 3) or Anya in the Frozen River (Act 5) and their cold resistance,
    /// less the difficulty's penalty, is below <see cref="ThawingColumnBelow"/>, or Travincal's High Council or Baal with it below nothing; else none.
    /// </summary>
    // Only once Duriel is next (the Summoner done, the way to the tombs open): carried for all of Act 2 they took a belt
    // column and four cells, room was left for two mana potions, and the Summoner's tries ended at 0% mana three times.
    public int Thawings() => BossAhead(QuestId.Act2TheSevenTombs, Town == AreaId.LutGholein)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSummoner).IsGoalMet()
        || BossAhead(QuestId.Act3TheGuardian, Town == AreaId.KurastDocks)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act3TheBlackenedTemple).IsGoalMet()
        && Resistance(StatId.ColdResist) < ThawingColumnBelow
        // (Travincal's Heirophants, whose Blizzards killed Ysmira at -37 %: run4218 04:37:01, 27 December 2026.)
        || BossAhead(QuestId.Act3TheBlackenedTemple, Town == AreaId.KurastDocks)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act3LamEsensTome).IsGoalMet()
        && Resistance(StatId.ColdResist) < 0
        // (Baal's second wave, whose cold mages killed Ysmira at -13 %: run4281 22:36:17, 27 December 2026.)
        || BossAhead(QuestId.Act5EveOfDestruction, Town == AreaId.Harrogath)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act5RiteOfPassage).IsGoalMet()
        && Resistance(StatId.ColdResist) < 0
        // (The Frozen River's Bone Mages, on the way to Anya: run4102 16:56:44, 25 December 2026.)
        || BossAhead(QuestId.Act5PrisonOfIce, Town == AreaId.Harrogath)
        && _reader.ReadQuests().GetValueOrDefault(QuestId.Act5RescueOnMountArreat).IsGoalMet()
        && Resistance(StatId.ColdResist) < ThawingColumnBelow ? 4 : 0;

    /// <summary>Their cold resistance, less the difficulty's penalty, under which Mephisto or the Frozen River ahead gets a column of thawing potions.</summary>
    public const int ThawingColumnBelow = 50;

    /// <summary>
    /// What each of the belt's four columns is for, by what lies ahead: healing in the first two, mana in the last one
    /// or two (a caster lives on it: two, the others one); a boss ahead whose blows poison (Andariel, Radament) gets the
    /// last column for antidotes, one whose blows freeze (Duriel, Mephisto) for thawing potions, so they are drunk with a key, not from the inventory.
    /// (Stage 42: the columns are their profile's <see cref="CharacterProfile.Belt"/>: a caster's two healing and two mana,
    /// the others' three and one, as before.)
    /// </summary>
    /// <remarks>A boss's special potions have their column while any is carried. With a rejuvenation carried a column is theirs (<see cref="WithRejuvenations(IReadOnlyList{PotionType}, PotionType?)"/>).</remarks>
    public PotionType[] BeltLayout()
    {
        // (Nor a column for thawing potions or antidotes with none carried: drunk in the High Council's first minute, their column stayed empty at every return, eight
        // healing potions for the character and the mercenary, and both without one 80 s later; run4230 07:28:28-07:30:23, 27 December 2026.)
        var layout = LayoutOf(Spared(Profile().Belt), Thawings() > 0 && Carries(i => i.IsThawingPotion) ? PotionType.Thawing
            : Antidotes() > 2 && Carries(i => i.IsAntidotePotion) ? PotionType.Antidote : null);
        // (Not for one still to be made: the potions bought for the cube went into the empty column, and none was made. With the
        // belt full they go to the inventory; the column is emptied once there is a rejuvenation for it.)
        return RejuvenationsCarried() > 0 ? WithRejuvenations(layout, LessDrunk) : layout;
    }

    /// <summary>
    /// The mana columns of their profile's belt given to healing, learned from how the belt comes back to town
    /// (<see cref="Observe"/>): 0 at first, never all of them. The character's: kept in <see cref="Folder"/> where set, else
    /// the process's.
    /// </summary>
    public int ManaColumnsSpared { get; private set; }

    /// <summary>
    /// Where what the belt has learned (<see cref="ManaColumnsSpared"/>, <see cref="LessDrunk"/>) is kept for them, so a
    /// restart does not forget it; null: the process's only.
    /// </summary>
    // (Forgotten at a restart, a Warlock's rejuvenation column was taken from mana on the tie, and they fought Baal with one
    // mana column of four, at 1 to 5% mana, run3650 18:31-18:36, 19 December 2026.)
    public DataFolder? Folder { get; init; }

    // Whose learned belt is held now (null: none read yet).
    private string? _learnedFor;

    /// <summary>
    /// The potions the character drank, counted by the drinker: what <see cref="Observe"/> learns from, where set; else the belt as it
    /// comes back, which a refill from the bag on the way leaves fuller than what the character drank.
    /// </summary>
    public PotionDrinker? Drinker { get; init; }

    // The drinker's count at the last visit.
    private (int Healing, int Mana) _drunkBefore;

    // What was learned of their belt, read once for them.
    private void Learned()
    {
        if (Folder is null || _player.Player().Name is not { Length: > 0 } character || character == _learnedFor)
            return;
        _learnedFor = character;
        try
        {
            var file = Folder.PathOf(StoreKey.ForCharacter("belt-learned", character), ".txt");
            if (File.Exists(file) && File.ReadAllText(file).Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var spared, var less]
                && int.TryParse(spared, out var columns))
                (ManaColumnsSpared, LessDrunk) = (columns, Enum.TryParse<PotionType>(less, out var kind) ? kind : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Nothing learned is read: it is learned again.)
        }
    }

    private void Keep()
    {
        if (Folder is null || _learnedFor is not { } character)
            return;
        try
        {
            DataFolder.WriteAllLines(Folder.PathOf(StoreKey.ForCharacter("belt-learned", character), ".txt"), [$"{ManaColumnsSpared} {LessDrunk?.ToString() ?? "-"}"]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Kept for this run only.)
        }
    }

    private BeltLayout Spared(BeltLayout belt) => Free() ? belt with { HealingColumns = belt.HealingColumns + belt.ManaColumns, ManaColumns = 0 }
        : belt.ManaColumns > 1 && FightsOnWithoutMana() ? belt with { HealingColumns = belt.HealingColumns + belt.ManaColumns - 1, ManaColumns = 1 }
        : ManaColumnsSpared == 0 ? belt
        : belt with { HealingColumns = belt.HealingColumns + ManaColumnsSpared, ManaColumns = belt.ManaColumns - ManaColumnsSpared };

    /// <summary>
    /// The belt as it came back to town, before it is filled: its mana columns still full while half its healing or more was
    /// drunk give one of them to healing (one is always kept); its mana under half gives one back. What the character drinks decides,
    /// not their class: a sorceress whose mana comes back on its own (Warmth, items) came back from the Hellforge with
    /// 8 Super Mana Potions and no healing one, and left the game for want of healing (run3536 12:54:20, run3534 12:37:23).
    /// </summary>
    /// <param name="belt">The belt on arriving.</param>
    /// <returns>What changed, in a player's words; null when nothing did.</returns>
    public string? Observe(Belt belt)
    {
        ArgumentNullException.ThrowIfNull(belt);
        Learned();
        var told = ObserveCore(belt);
        Keep();
        return told;
    }

    private string? ObserveCore(Belt belt)
    {
        var layout = BeltLayout();
        int manaPlanned = layout.Count(t => t == PotionType.Mana) * belt.Rows, healingPlanned = layout.Count(t => t == PotionType.Healing) * belt.Rows;
        // What came back of each kind: what was drunk since the last visit, by the drinker's count, where there is one. (The
        // belt alone tells it wrong once refilled from the bag on the way: a Warlock's mana column came back full after a
        // trip of drinking mana, their rejuvenations took it, and they fought the Ancients' Way at 1 to 7 % mana with one column
        // of four, run3644, 17:09 to 17:13 on 19 December 2026.)
        int mana, healing;
        if (Drinker?.DrunkFromBelt is (int healingDrunk, int manaDrunk))
        {

            (int h, int m) = (healingDrunk - _drunkBefore.Healing, manaDrunk - _drunkBefore.Mana);
            _drunkBefore = (healingDrunk, manaDrunk);
            (mana, healing) = (Math.Max(0, manaPlanned - m), Math.Max(0, healingPlanned - h));
        }
        else
            (mana, healing) = (belt.Items.Count(i => i.IsManaPotion), belt.Items.Count(i => i.IsHealingPotion));
        // (The kind more of which came back is the one a rejuvenation column is taken from.)
        if (manaPlanned > 0 && healingPlanned > 0 && mana * healingPlanned != healing * manaPlanned)
            LessDrunk = mana * healingPlanned > healing * manaPlanned ? PotionType.Mana : PotionType.Healing;
        if (manaPlanned > 0 && mana >= manaPlanned && healing * 2 <= healingPlanned && ManaColumnsSpared < Profile().Belt.ManaColumns - 1)
        {
            ManaColumnsSpared++;
            return $"The belt came back with its {mana} mana potions untouched and {healing} of {healingPlanned} healing ones: a mana column becomes a healing one.";
        }
        else if (ManaColumnsSpared > 0 && mana * 2 < manaPlanned)
        {
            ManaColumnsSpared--;
            return $"The belt came back with {mana} of {manaPlanned} mana potions: a healing column becomes a mana one again.";
        }

        return null;
    }

    /// <summary>
    /// The layout with a column for rejuvenation potions: the last one of the kind holding the most, of mana when as many hold
    /// healing as mana. A rejuvenation gives life and mana both (35 %, a full one all; Arreat Summit, "Potions"), and their healing
    /// is what keeps them alive: a caster's two healing and two mana became one healing beside two mana, and their healing ran out
    /// in the Chaos Sanctuary (run2732). As it is when no kind has two.
    /// </summary>
    /// <param name="layout">The four columns.</param>
    public static PotionType[] WithRejuvenations(IReadOnlyList<PotionType> layout) => WithRejuvenations(layout, null);

    /// <summary>
    /// The layout with a column for rejuvenation potions, taken from <paramref name="lessDrunk"/> when it has two columns or
    /// more (the kind more of which came back to town last time), else as <see cref="WithRejuvenations(IReadOnlyList{PotionType})"/>.
    /// </summary>
    // (Mana's column given up on a tie left a Warlock one column of mana in the Chaos Sanctuary: four potions gone by 15:32,
    // then a minute at 0 to 5 % mana with no shot, and out of the game, run3638, 19 December 2026. What the character drinks decides.)
    public static PotionType[] WithRejuvenations(IReadOnlyList<PotionType> layout, PotionType? lessDrunk)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var columns = layout.ToArray();
        int healing = columns.Count(t => t == PotionType.Healing), mana = columns.Count(t => t == PotionType.Mana);
        if (columns.Contains(PotionType.Rejuvenation) || Math.Max(healing, mana) < 2)
            return columns;
        var from = lessDrunk is PotionType.Healing && healing >= 2 ? PotionType.Healing
            : lessDrunk is PotionType.Mana && mana >= 2 ? PotionType.Mana
            : healing > mana ? PotionType.Healing : PotionType.Mana;
        columns[Array.LastIndexOf(columns, from)] = PotionType.Rejuvenation;
        return columns;
    }

    /// <summary>
    /// The potion kind more of which came back to town in the belt last time, its share of its columns (<see cref="Observe"/>);
    /// null until a trip has shown one. Kept as <see cref="ManaColumnsSpared"/> is.
    /// </summary>
    public PotionType? LessDrunk { get; private set; }

    /// <summary>
    /// The belt's four columns of <paramref name="belt"/>, with <paramref name="special"/> (antidotes, thawing potions)
    /// in the last column when a boss ahead asks for it. A mana column stays then: the column before the special one
    /// holds mana when the layout has mana and the first three columns hold none (healing, healing, mana, the special
    /// one, for every layout of today, as before).
    /// </summary>
    public static PotionType[] LayoutOf(BeltLayout belt, PotionType? special)
    {
        ArgumentNullException.ThrowIfNull(belt);
        var columns = belt.Columns().Concat(Enumerable.Repeat(PotionType.Healing, 4)).Take(4).ToArray();
        if (special is not { } kind)
            return columns;
        if (belt.ManaColumns > 0 && !columns[..3].Contains(PotionType.Mana))
            columns[2] = PotionType.Mana;
        columns[3] = kind;
        return columns;
    }

    /// <summary>
    /// The bottom potion of a column holding <paramref name="type"/> beyond what the layout plans for it (healing potions
    /// picked up fill any empty column, the mana columns too, and the mana potions then stay in the inventory: none were
    /// bought, the inventory counted), the column with the fewest first; null when the kind has no more columns than
    /// planned. Drunk before the others, so the column empties for its own kind.
    /// </summary>
    public Item? Surplus(Belt belt, PotionType type)
    {
        ArgumentNullException.ThrowIfNull(belt);
        var columns = Enumerable.Range(0, 4)
            .Select(c => belt.Items.Where(i => i.Position.X % 4 == c).OrderBy(i => i.Position.X).ToList())
            .Where(column => column.Count > 0 && InventoryRoom.FitsColumn(column[0], type) && column[0].Position.X < 4)
            .ToList();
        return columns.Count > BeltLayout().Count(t => t == type) ? columns.MinBy(column => column.Count)![0] : null;
    }

    // Whether such a potion is carried, in the belt or the inventory.
    private bool Carries(Func<Item, bool> potion) =>
        _reader.ReadInventory() is var inventory && (inventory.Belt.Items.Any(potion) || inventory.Items.Any(i => i.Location == ItemLocation.Inventory && potion(i)));

    /// <summary>Rejuvenations carried, in the belt and the inventory (full ones too).</summary>
    public int RejuvenationsCarried()
    {
        var inventory = _reader.ReadInventory();
        return inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsRejuvenationPotion)
            + inventory.Belt.Items.Count(i => i.IsRejuvenationPotion);
    }

    /// <summary>The gems kept for the cube's socket recipes; null: none is.</summary>
    public Items.ISocketBases? SocketBases { get; init; }

    /// <summary>
    /// A rejuvenation to make: the cube carried, a chipped or standard gem carried or in the stash's stacks, fewer than
    /// Rejuvenations, room to work.
    /// (Room is wanted only to buy the potions for it: the cube itself takes its seven inputs out of the inventory.)
    /// </summary>
    public bool WantsCubeRejuvenation(bool toBuy = true) =>
        _carried.HasItem(ItemId.HoradricCube) && RejuvenationsCarried() < RejuvenationReserve()
        && RejuvenationGems(_reader.ReadInventory().Items, SocketBases).Count > 0 && (!toBuy || InventoryRoom.FreeCellsOf(Carried()) >= 2);

    /// <summary>
    /// The gems a rejuvenation can be made with: the chipped and standard ones carried, then those in the stash's stacks (the character
    /// had nineteen there, and made none for want of a gem); the chipped ones first, and those of a colour kept for a base's sockets
    /// last, once no other is there.
    /// </summary>
    /// <param name="items">What the character owns.</param>
    /// <param name="sockets">The gems kept for the cube's socket recipes; null: none is.</param>
    // (Never those, at first: two chipped sapphires, a chipped amethyst and a topaz lay in the stash, some eightieth part each of the
    // perfect gem a socket recipe takes, and Aldren went back to Duriel visit after visit with "no chipped or standard gem to spare"; with three
    // rejuvenations a visit had taken Duriel from 99 to 25 %, without them each took 5 to 13; run3956 22:00:12, 23 December 2026.)
    public static IReadOnlyList<Item> RejuvenationGems(IEnumerable<Item> items, Items.ISocketBases? sockets) =>
        items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.StackedStash && (i.IsChippedGem || i.IsStandardGem))
            .OrderBy(i => sockets?.KeepsGem(i.Class) == true).ThenBy(i => i.Location != ItemLocation.Inventory).ThenBy(i => !i.IsChippedGem).ToList();

    private bool BossAhead(QuestId quest, bool inItsAct) =>
        inItsAct && !_reader.ReadQuests().GetValueOrDefault(quest).IsGoalMet();

    // The VendorPanel's purse: carried and stashed.
    private int Purse() => _reader.ReadInventory() is var i ? i.Gold + i.StashGold.Sum() : 0;

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
}
