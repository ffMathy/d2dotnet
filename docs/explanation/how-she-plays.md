# How she plays

What the library's defaults do in the game, and why. Every rule here is a role with a default you can replace (see
[The layers](layers.md)); the numbers are options records, learned in play and from the guides named beside them in the
code.

These pages say "she" for the character, as the bot's own is a Sorceress; a Barbarian, Paladin, Necromancer, Druid or
Warlock is "he", and the overlay speaks of him so.

## Where she goes

- **The quickest way there**: a waypoint she has is taken whenever it saves walking, and where her own level has none,
  she walks first to the nearest level that has one when that and the waypoint leave at least two levels fewer to walk,
  out from town and home to it alike.
- **Teleportation pads**: where no walk leads to where she is going but the level has pads (the Arcane Sanctuary's), she
  walks to the pad nearest her goal of those she can reach, steps on it, and looks for the way again from where it
  leaves her, a pad she used on that walk not taken again; so a character who cannot teleport reaches Horazon's Journal.
- **The quests**, every one of the five acts, side quests included, in each difficulty in turn. At the Cairn Stones each
  dark stone is touched once a round, as they light only in the order on the Scroll of Inifuss; a round that lights none
  means the stones are shut, and she goes for the scroll. At Travincal every member of the High Council is killed, the
  plain Council Members as well as the three named ones, as the Blackened Temple asks; those that wandered out of sight
  are looked for round the temple.
- **Levelling** where a minute gives her the most experience of the places safe for her: each area ranked by what its
  kills give by the game's tables, the trip there and the new game included. Where an area's ordinary monsters give her
  nothing she passes them by for its champions, uniques and bosses. Once they can be reached, **Baal's waves** are her
  levelling, with her area skill laid where each wave comes out. Where she levels in a boss's lair, the boss is killed
  too: in the Tower Cellar the Countess, for her runes. A level she has already cleared in this game, for a quest or
  for levelling, is not levelled in again until a new game brings its monsters back.
- **No quest or place asks for a level**: she goes to each quest at the level she has, the Den of Evil at level 1 as an
  act boss, and only after more than five tries that end in flight or death does she level for it: a level above the
  one she was first beaten at, and a level more for every third flight or second beating by the boss after that. The
  tries are counted for each line of the quest's log: the game writes that line from the quest's state and the quest
  items she carries, both read from memory, so Khalim's Eye, Brain, Heart and Flail (one quest in the game) count apart,
  and a quest whose log has moved on starts counting again The count is kept across restarts, but not across a new build of
  the library: tries made by her old way of fighting say nothing of the new one.
- **An act's guide refuses her**: when the guide to the next act (Warriv, Meshif) will not take her, the act's
  last quest is taken up again although its log counts the boss dead (Duriel killed, Tyrael and Jerhyn not talked to
  yet), and played to its end before the journey is tried again. Harrogath is reached only through the red portal Tyrael
  opens once Diablo is dead in the same game: after the kill she always goes to him, and in a game without that portal
  she kills Diablo again rather than ask Tyrael's menu, which never offers the way. What the
  monsters of a quest's place are foreseen to do to her is said in the log and never holds it back: only her real tries do.
- **Gold** when she is broke or saving for something named (her mercenary first of all): a gold hunt that stops for
  champions, uniques and chests only. Broke means less than a town visit needs: what her repairs have cost so far (the most the
  smith has taken from her, kept with the character) and a full belt of the potions her difficulty's shops sell, at the
  item table's prices. Potions are bought with any gold beyond what her repairs cost, of the strongest kind the shop sells whose potions for the visit cost at most a fifth of her gold. A build that lives on mana carries four mana potions beside the belt while her mana is under 100. Her mercenary is brought back only with that much left
  over (and when he is dead before a boss and she has his price, she goes to town for him before the boss, however short his last life was, unless he died again on the way since such a trip in the last ten minutes: then she fights the boss without him), and potions and scrolls are bought by their table price, not by a price read from the shop. What a vendor asks
  for a piece of gear is worked out as the game does it, from its tables: the item's worth, what its quality, affixes and
  bonuses add, the vendor's own rate and the quest rewards that lower it; each purchase checks it against the gold paid.
- **Runs** for a runeword's runes (the Countess), put off while she is short of the level they ask.

## How she judges danger

Every monster, pack and area is judged against her own stats by the game's tables: harmless, a nuisance, a danger or
deadly. Packs are measured as she fights them (what they took, how often each kind strikes), and what was said of a place
is held against what it really took on her last tries there. A place is shut only after several tries prove it too much.
What is foreseen never makes her leave or turn back: not a lightning-enchanted monster judged deadly to fight, not a way
into an area still guarded after she fought at it. She leaves on what is really taken from her, when her potions cannot
keep up with it.
Monsters immune to all her skills get a Lower Resist first where her build carries one (a Sorceress, from Nightmare and
level 30, from a wand on her weapon swap: it breaks an immunity just over 100), then are left to her mercenary: she comes up near enough for him to fight them (he
follows her) and keeps clear of their reach. Only those she could reach count: one round a wall, which he would not go
to either, is not waited for, nor held as a pack to fight where her next hop lands. When he does not get them within
seconds they are left behind for a minute, not waited for again. A boss immune to all her skills whom her mercenary
cannot kill (he dies, or takes nothing off him) is left with the game: a new game rolls the boss's modifiers anew. Whatever she waits for, him included, she keeps giving
him potions from her belt when his life falls: he is looked after at every wait, not only while she fights or walks.

## How she fights

- The skill that does the most to this target: its resistances (with its champion or unique mods), her masteries and her
  gear counted. An area skill goes where a pack will be when it lands, shots are led by the missiles' speed, and no more
  shots are sent than a target needs.
- **Cooldowns and casts come from the game**: a skill's cooldown is skills.txt's, a cast lasts her faster cast rate's
  frames, and a click on a warp, an item or a chest waits until her cast is over. While a skill cools down she casts another
  that hurts the monster (an Ice Bolt at one immune to fire while her Frozen Orb comes back), unless the first is back before
  that cast would end.
- Raisers and summoners first, then those that curse her (the Oblivion Knights), those that heal the others (the Zakarum priests, the Council) and aura enchanted bosses (a Conviction aura takes 80 off each of her resistances), from a little further than the rest and whatever else she passes by, but not one her shots on their way already kill; with one behind its pack or a wall, she hops to where she can shoot it; a boss's guards fought until they stop coming, unless some breed more and her fights leave them no fewer: then the boss himself; one that blows up shot on its way to her.
  When the pack stands between her and a raiser, she hops to a spot with a free shot at it, out of reach of where the
  others will be by the end of her next two casts.
- **Teleporting round packs**: every landing on her way costs more for each monster she knows of near it, so her
  teleports go round a pack when the way round is a few hops at most, and the way is planned again as soon as more come
  into sight ahead. Each monster is weighed where it can be by the time she lands, by how fast it is: a fast one, such as
  Travincal's Zealots, keeps her landings further off than a slow one, and she does not hop on when they would be at the
  next landing as she gets there.
- **Leaping where it is quicker**: a Barbarian's Leap goes over what only stops walking (water, the void, a crate, a
  barrel), never through a wall or what blocks his sight, so unlike a teleport it never aims into the next room: his
  landings come from a search of their own, the teleport's search with that rule on every leap. On his way he leaps
  wherever the way by leaps is shorter than the walk.
- **Each skill's own reach**: "in range" is as far as the skill she would cast flies, from the game's own tables (how fast
  its missile goes and for how long), never further than her build casts: a Frozen Orb's orb bursts some 14 steps out, so
  she comes that close to cast it, while a Fire Ball or a Meteor reaches across the screen. She walks closer for her best
  skill only when none of her others reaches from where she stands: with a boss coming at her 20 steps away she throws Fire
  Balls, not a walk to him for a Frozen Orb, as long as what reaches does at least half as much to him.
- **What is in range first**: she never walks towards a monster out of range while another she can hurt is in range with a
  clear line: that one is fought first. For a character who swings, "in range" is a step or two away, not only the
  weapon's reach, when it is nearer than the one he was walking to. One who raises the dead, lays curses, heals the others or spreads an
  aura is never left for one that matters less: Radament is not left for the Burning Dead he raises.
- **A fight nearly won is finished**: each fight has a time it is given up after, but when the monster's life, at the
  pace it has fallen, would be gone within four seconds more, she stays on it.
- **A step back before they are on her**: two or more monsters beside her, a boss or a champion, and she steps back to a
  spot with a clear shot. Monsters still running up count as beside her once they would be by the end of her next two
  casts, by how fast each kind runs, and she steps back clear of where they will be by her next cast, not only of where
  they stand. She does not wait for a whole pack to arrive. With Teleport, or another hop, she looks for that spot as
  far as one hop reaches and goes straight there; on foot, within a short run. Between two steps back she casts once:
  a step, a cast, a step.
- **Away from a boss before it is on her**: a boss within 7, or one that would be before she is away (the cast she is in
  and the teleport after it), and she goes first a few steps past its reach, never further than she shoots from, with a
  clear shot back at it. One too fast to stay ahead of and still shoot is stepped away from only once it is within 7. A boss with no ranged attack is shot from a few steps ahead of it, as the guides fight Hephasto. This is a ranged build's way: one who fights in melee stays at the boss.
- **A clear spot to shoot from**: when the way closer to a monster out of range leads into a crowd, she goes once to a
  spot in range with a clear line and room from the others (teleporting where she can), rather than giving that monster up.
  A character who fights at arm's length (a Barbarian) walks on into the crowd: it is where his blows land. With four
  or more round him in the open, he first takes a few steps to a wall, a corner or a corridor, so that fewer reach him at
  once and those that do come from the front.
- **Behind a wall from a pack that shoots**: when three or more archers or casters have a clear line to her and her life
  is going (15 points in three seconds, or below 60 %), she takes a few steps to a spot behind a wall that at most one of
  them can see, waits there up to five seconds, and shoots those that come round it one by one. This is for every class.
- **Round a bend from a pack**: when the one she fights stands round a wall and the way round leads into a pack, she does
  not walk into them: she holds where she is up to four seconds for them to come round into her line, and only then
  looks for another.
- **Out of a crowd her potions cannot keep up with**: she teleports out of a pack that would empty her life within five
  seconds, its blows weighed against what her healing potions give a second, with the rejuvenation potions in her belt
  counted as life she still has, so a full belt keeps her fighting where an empty one takes her out; and only while her life
  is really falling at that pace (what she lost in the last three seconds would empty it within ten), not while she holds. Wherever she
  teleports out of monsters (a pack, a curse, her mercenary's rescue, those she cannot hurt), she lands clear of where
  each of them will be once she has landed and cast, by how fast each one runs, not of where it stands now; only when no
  spot is clear of that does she take the clearest of where they stand.
- **A guarded spot from as far as she sees its guard**: on the way to a place a boss guards (the Hellforge, the Tree of
  Inifuss, the Cairn Stones) she stops as soon as the boss is in sight, and the fight starts from there, not on the spot
  among his pack.
- **Where she flees to**: every hop away from monsters lands as far as she can from all those near any spot she could hop
  to, not only those round her, so she does not draw in a pack just beyond; never in fire, a hydra or a trap when there is
  clear ground; and back over ground she has already been over before new ground.
- **A town portal away from them**: with a pack or a boss round her, she hops clear of them before she opens a town
  portal, the one she leaves standing as a way out before a boss fight too, so she is not struck while it opens, and her way back through it does not come out among them again (they stand
  where she left them while she is in town). On the way out, a monster whose attacks reach past that distance anyway
  (Diablo's red lightning) is no reason to walk: she opens the portal where she stands. A portal of hers left standing is taken when it is near, but not when a pack stands round it that she would have to go
  in among: then she hops clear of them and opens another; when her steps
  bring her no nearer to it (it stands beyond a wall), she opens a new one where she stands and goes into that one.
  Her tome of town portals is filled again on every visit to town where it holds fewer than 8. With no portal at all she
  runs back to town; when that walk gets her nowhere, she leaves the game, and the new one starts in town.

## How she stays alive

- Her life is looked at every 50 ms, in every wait, by the heartbeat: potions by a controller that weighs what she loses
  a second against what each potion gives, a rejuvenation in a burst, and town or a new game when nothing else saves her.
  A potion goes at once, beside a cast under way, as a player drinks while casting: it never waits for a click to end
  (only for a Shift-held one, so it is not given to her mercenary).
- **A watch of her own**: while the bot is busy thinking (a path searched) and not looking, a second thread looks at her
  life every 50 ms: it drinks for her, and when she must leave it opens the game's menu, which stops the game at once.
- **A teleport away first**, to a spot clear of the monsters with her potions drunk there, but only while she would
  still live to leave the game from where she lands: lower than that, she leaves the game at once. Out of potions she
  teleports clear all the same: leaving would bring the whole level back. When only a poison's seconds still to come
  would bring her down, she goes to town by portal to be cured instead of leaving: what she killed stays dead.
- **A belt shared by what she drinks**: the potions she drinks between two visits to town are counted by kind (the belt
  alone would not tell, as it is topped up from the bag on the way). When she drank no mana while her healing ran out, one
  of her mana columns holds healing potions from then on (one mana column always stays); when she drinks most of her mana,
  it holds mana again. A column for rejuvenation potions is taken from the kind she drank less of, so a caster whose mana
  runs dry keeps both her mana columns. What the belt has learned so is kept with the character, so a restart of the bot
  does not forget it. Healing potions picked up into a mana column are drunk in town, where potions are
  cheap, whenever the empty columns are too few for the kinds that lack one, so her mana potions always have their columns.
  A melee build, who takes the blows a caster keeps away from, carries a belt column's worth of healing potions in the bag
  besides, and a mercenary's share comes on top of it: the belt is topped up from them in the field, on the way when no
  monster is near, and in the middle of a fight as soon as the belt's last healing potion is drunk.
- **Out of mana, her weapon**: with no skill she can pay for, a caster swings her staff or dagger at the monster, held
  on it as a melee build's blows are. In Normal she fights on so, and waits for her mana only past Normal, where a swing
  of hers does too little; there she waits only with nothing near. Among monsters with no mana potion left and a
  weapon that does not fight on (or a pack of three or more, which a caster does not walk into to swing), she goes to
  town by portal for more, at most once a minute, and comes back through it with what she killed still dead. An empty
  mana column is refilled from her spares at once, as an empty healing one is.
- **Only potions worth a belt slot**: one that heals less than half of the strongest of its kind she carries (a Healing
  Potion beside Super ones) is left on the ground.
- **Out of a dying cold enchanted monster's reach**: such a monster casts a Frost Nova where it dies. Before her last
  shots at one about to die (at 60% of its life or less), she steps well beyond the nova's reach (some 16 subtiles, from
  the game's missile table, and 6 more for its walk and her landing), to a spot out of reach of every such monster
  about to die, and shoots from there.
- **A pick-up or a chest breaks off on peril**: picking up, opening a chest or a shrine stops the moment her life falls a tenth within
  a second or monsters that are a danger come near (`PerilWatch`), and the fight or the flight takes over. She stops at
  the next safe point of it: on the way to the item, between the looks for it to leave the ground, in the wait for a
  chest's lid and its drop; a click already sent is let finish.
- **A new game only when still needed**: with the game's menu open (the game stands still), her life is looked at once
  more before Save and Exit; when her potions have brought it back since, the menu closes and she plays on.
- Fire, poison and storms on the ground are walked round, never into; so are the hydras a monster raises (the Council's in
  Travincal) and the traps, which are never fought but never stood on either. Caught by a hydra, she steps out beyond the
  reach of every hydra's bolts at once, as the guides kite the Council away from theirs, not just a few steps off the one.
- **Diablo's seals on foot**: before a seal's boss and his pack come out, she walks off the seal to her own town portal
  when one stands near, or opens one where she waits, so that running from the pack is a trip to town and back in the same
  game, the seals still open.

## What she wears and keeps

- **One judge of "better"**: the outfit planner weighs whole outfits (one hand and a shield against two hands, her charms
  counted) for her and her mercenary; what she keeps, sells, buys, gambles and crafts all asks it.
- Runewords from the runes she has, with bases bought or hunted, the guides' picks for her build first (Stealth, Lore,
  Spirit for a Sorceress; each class's from its levelling guides). Runes a better runeword needs are kept for it, and a
  base a shop sells far better is waited for, each for an hour at most: then what she can make now is made; crafts and rejuvenations made in the Horadric Cube;
  rings, amulets and circlets gambled once gold dwarfs her needs.
- **The stash as a buffer**: an outfit's pieces come out of the stash all at once or not at all; when the bag lacks room,
  what she carries (charms too) is parked in the stash for the swap and carried again once what came off is stored,
  the bag laid out anew for them; what still has no room waits there for the next visit, even in a new game.
- **A full stash trades places**: with every page full, a better unique or set item takes the place of the worst one nobody
  wants, which is sold; when the bag has no room to take that one out first, she lays the better one on it, the game
  hands it up, and it goes into the bag where the better one lay.
- **Room kept to park in**: the stash keeps nine cells free, for what she parks to make room in her bag (the potions
  and gem of the cube's rejuvenations). A unique or set item of no use to her never takes them; while they are not free,
  the ones of no use worth least on her own page are taken out and sold at that visit.
- **Charms leave room**: she carries the best charms for her class, but only as many as still leave a 4 by 4 block of
  the bag free for loot, keys and tomes; a weaker one is sold at the next visit.
- **Event pieces in the stash**: the Pandemonium keys, organs, essences and token, the Standard of Heroes and the like
  (quest items of no quest, by the game's tables) go to the stash at the next visit, not carried in the bag.
- **A quest item before any treasure**: with no room in the bag for a quest item (the Hellforge Hammer, Khalim's Flail),
  she drops what costs least to lose right there, a unique or set item too, even one she meant to wear, but never a
  runeword, a tome, the cube or another quest item. One she already holds one of (a second Wirt's Leg) is left lying: the
  game gives no second.
- **Cast speed by the frame**: faster cast rate counts only at the steps that take a frame off her cast, and each step
  is worth the casts a second it adds, so gear that would cost her a step must make up for it.
- Stat points: Strength and Dexterity only for what her gear needs, her gear's own Strength counted; the rest Vitality,
  as the guides have it.
