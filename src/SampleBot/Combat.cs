using D2Dotnet;
using D2Dotnet.Game;

/// <summary>How a character attacks one monster, once per call.</summary>
internal interface ICombat
{
    void Attack(Bot bot, MainPlayer player, Monster target);

    /// <summary>A Meteor at the spot (a pack where a teleport would land), when she has it; false when none was cast.</summary>
    bool MeteorAt(Bot bot, MainPlayer player, Point at) => false;

    /// <summary>
    /// True when the attack it would make now stops at the first monster it meets (a bolt, a fireball, a melee swing),
    /// so a monster in between takes the hit; false for area and piercing skills (Blizzard, Meteor, Lightning...).
    /// </summary>
    bool StopsAtFirstHit(Bot bot, MainPlayer player);

    /// <summary>
    /// The resistance stat against the attack it would make now (fire for Fire Bolt...), or null for a physical
    /// attack. A monster with 100 or more there is immune to it.
    /// </summary>
    StatId? ResistanceAgainst(Bot bot, MainPlayer player);

    /// <summary>True when one of the character's attacks can hurt the monster.</summary>
    bool CanHurt(Bot bot, MainPlayer player, Monster target);

    /// <summary>True when the attack on the monster now would be the left skill (the staff).</summary>
    bool Melees(Bot bot, MainPlayer player, Monster target) => false;
}

/// <summary>
/// Attacks with the best skill the character has and can pay for, from a table per class (strongest first): the skill
/// must be the selected right skill already, or be bound to a skill key, which selects it. Without one it uses the
/// right skill when it can pay for it, else the left skill (walking up to melee).
/// </summary>
/// <remarks>
/// Pressing a skill key in D2R puts the skill on the right mouse button. Skills are cast standing still (shift), so a
/// miss does not walk the character into the pack.
/// </remarks>
internal sealed class ClassCombat : ICombat
{
    // The attack skills of each class, strongest first. The other classes' tables come when they are played.
    private static readonly Dictionary<CharacterClass, SkillId[]> AttackSkills = new()
    {
        [CharacterClass.Sorceress] =
        [
            SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.GlacialSpike,
            SkillId.FireBall, SkillId.Lightning, SkillId.IceBlast, SkillId.ChargedBolt, SkillId.IceBolt, SkillId.FireBolt,
        ],
    };

    private SkillId? _selected;

    // The time of each part of the last choice (see Choose).
    private string _chooseLaps = "";

    // Where each monster was seen lately (the last two seconds), for telling which stand still.
    private readonly Dictionary<UnitId, List<(DateTime At, Point Position)>> _seen = [];

    private void Observe(IEnumerable<Monster> monsters)
    {
        var now = DateTime.UtcNow;
        foreach (var monster in monsters)
        {
            if (!_seen.TryGetValue(monster.Id, out var track))
                _seen[monster.Id] = track = [];
            track.Add((now, monster.Position));
            track.RemoveAll(t => now - t.At > TimeSpan.FromSeconds(2));
        }

        if (_seen.Count > 500)
        {
            foreach (var gone in _seen.Where(kv => kv.Value.Count == 0 || now - kv.Value[^1].At > TimeSpan.FromSeconds(5)).Select(kv => kv.Key).ToList())
                _seen.Remove(gone);
        }
    }

    // True when the monster has been seen for at least 0.4 s and has moved at most 2 subtiles in that time (standing,
    // or fighting in place); unknown counts as moving.
    private bool StandsStill(Monster monster) =>
        _seen.TryGetValue(monster.Id, out var track)
        && track.Where(t => DateTime.UtcNow - t.At >= TimeSpan.FromMilliseconds(400)).ToList() is { Count: > 0 } older
        && older.All(t => t.Position.DistanceTo(monster.Position) <= 2);

    /// <summary>
    /// Meteor only at a pack standing still: three or more monsters within 5 of the target (it included), none of them
    /// moving much, or at a boss standing still. (It falls a second after the cast, where they were: monsters on the move walk out of it, and one
    /// alone is better hit by Fire Ball or Fire Bolt.)
    /// </summary>
    private bool MeteorFits(Bot bot, Monster? target)
    {
        if (target is null || MeteorBurning(bot))
            return false;
        var pack = bot.Enemies(target.Position, 5).ToList();
        if (pack.All(m => m.Id != target.Id))
            pack.Add(target);
        Observe(pack);
        // A boss standing still (Diablo casting, Mephisto in place) is a pack of its own: its life is worth the delay.
        if (target.Type is MonsterType.Unique or MonsterType.SuperUnique && StandsStill(target))
            return true;
        return pack.Count >= 3 && pack.All(StandsStill);
    }

    /// <summary>The attack skills of the class, strongest first (none for a class without a table yet).</summary>
    public static IReadOnlyList<SkillId> AttackSkillsOf(CharacterClass characterClass) =>
        AttackSkills.TryGetValue(characterClass, out var table) ? table : [];

    // Skills that land where they are aimed, go through monsters or jump between them.
    private static readonly HashSet<SkillId> PassOver =
    [
        SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.Lightning,
    ];

    // The element of each attack skill, by the resistance that stops it.
    private static readonly Dictionary<SkillId, StatId> Elements = new()
    {
        [SkillId.FireBolt] = StatId.FireResist, [SkillId.FireBall] = StatId.FireResist, [SkillId.Meteor] = StatId.FireResist,
        [SkillId.IceBolt] = StatId.ColdResist, [SkillId.IceBlast] = StatId.ColdResist, [SkillId.GlacialSpike] = StatId.ColdResist,
        [SkillId.Blizzard] = StatId.ColdResist, [SkillId.FrozenOrb] = StatId.ColdResist,
        [SkillId.ChargedBolt] = StatId.LightningResist, [SkillId.Lightning] = StatId.LightningResist, [SkillId.ChainLightning] = StatId.LightningResist,
    };

    // Skills that hit everything round where they land.
    private static readonly HashSet<SkillId> AreaSkills =
    [
        SkillId.FireBall, SkillId.Meteor, SkillId.Blizzard, SkillId.FrozenOrb, SkillId.ChainLightning,
    ];

    public StatId? ResistanceAgainst(Bot bot, MainPlayer player) =>
        Choose(bot, player) is { } skill && Elements.TryGetValue(skill, out var element) ? element : null;

    public bool StopsAtFirstHit(Bot bot, MainPlayer player) => Choose(bot, player) is not { } skill || !PassOver.Contains(skill);

    public void Attack(Bot bot, MainPlayer player, Monster target)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // (Where a slow start's time goes: the choice, the aim, and the collector's pauses meanwhile.)
        var pausedBefore = GC.GetTotalPauseDuration();
        var skill = Choose(bot, player, target);
        var choosing = watch.ElapsedMilliseconds;
        // At the height that puts this kind of monster under the cursor, so the cast goes at it; with the input hook in,
        // the cast goes at the target held as the hovered unit (below) wherever the cursor is, and the height is not
        // looked for on the screen (four hover probes for each new kind of monster: a second standing before the
        // first cast at a Devilkin, a Dark Stalker, a Ghost).
        var height = bot.Hover is null ? bot.AimHeightFor(target) : bot.Window.AimHeight;
        if (watch.ElapsedMilliseconds > 150)
            Bot.Log($"Slow attack start: {watch.ElapsedMilliseconds} ms choosing and aiming at {target.Class} ({choosing} ms choosing, "
                    + $"{(GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds:0} ms of it the collector's pauses; the choice's parts: {_chooseLaps}).");
        if (!MeteorOnHerself(bot, player))
            MeteorAtMercenary(bot, player);
        bot.Aim(player.Position, target.Position, height);
        if (skill is { } chosen)
        {
            Select(bot, player, chosen);
            _selected = chosen;
            // A burst of casts, a click every 90 ms (40 ms plus the click's 50 ms settle; a click during a cast is ignored,
            // so the next cast starts at most 90 ms after the last one ends, not 190 as at 140 ms: a cast takes
            // about half a second), each aimed where the target is now, until it dies or for at most 0.9 s; the fight's
            // checks (other monsters, the line, potions) between bursts.
            var deadline = DateTime.UtcNow.AddMilliseconds(900);
            var aim = target;
            // The target held as the game's hovered unit for the burst: each cast goes at it by its id, wherever its
            // selection box is (the pixel aimed at missed tall Oblivion Knights). The aim stays on it too, for a game
            // that drops the hover.
            using var held = bot.Hover?.Holding(UnitType.Monster, target.Id);
            // Nothing at arm's length when the burst starts: it stops once something steps up (Andariel closing in),
            // for the fight to step back from it.
            var clearAtStart = !bot.Enemies(player.Position, 3).Any();
            while (true)
            {
                bot.Input.RightClickStandingStill();
                Clock.Sleep(TimeSpan.FromMilliseconds(CastClickMs), "ClassCombat.Attack");
                var me = bot.Player();
                if (me.Mode == 4)
                    bot.LastFlinch = DateTime.UtcNow;
                // Past the deadline: back to the fight's checks only while a cast is under way (they then overlap it),
                // at most 600 ms later. (Ended on the deadline with her already standing, the checks before the next
                // burst left her idle about 250 ms, some 2,000 times a night.)
                if (DateTime.UtcNow >= deadline && (!me.IsIdle || DateTime.UtcNow >= deadline.AddMilliseconds(600)))
                    return;
                bot.DrinkIfNeeded(me);
                if (bot.Reader.ReadMonsters().FirstOrDefault(m => m.Id == aim.Id) is not { } now || now.LifePercent == 0)
                    return;
                if (clearAtStart && bot.Enemies(me.Position, 3).Any())
                    return;
                aim = now;
                Observe([now]);
                bot.Aim(me.Position, aim.Position, height);
            }
        }

        bot.Input.LeftClick();
        Clock.Sleep(TimeSpan.FromMilliseconds(250), "ClassCombat.Attack");
    }

    // The right skill made the one given, by its key: pressed until it is (polled every 15 ms, at most 150 ms). (Stage 20
    // of docs/architecture.md: the select is the library's SkillCaster, SkillSelectTiming.InFight.)
    private static void Select(Bot bot, MainPlayer player, SkillId chosen)
    {
        // The key selected something else: the game's hotkeys changed under the bot (a new game loads the saved ones).
        if (bot.Caster.SelectRight(player, chosen, SkillSelectTiming.InFight, "ClassCombat.Select") is RightSkillSelection.NotSelected)
            bot.SkillKeyFailed(chosen);
    }

    private DateTime _lastSelfMeteor = DateTime.MinValue;

    /// <summary>
    /// Monsters at arm's length (within 3, one not resisting fire almost fully): a Meteor at her own feet, at most one
    /// every 3 s. Her own Meteor does not hurt her, and those hitting her stand where it lands a second later.
    /// </summary>
    private bool MeteorOnHerself(Bot bot, MainPlayer player)
    {
        if (DateTime.UtcNow - _lastSelfMeteor < TimeSpan.FromSeconds(3)
            || MeteorBurning(bot)
            || !bot.CanCast(player, SkillId.Meteor)
            // Not at a point or two: a level 1 Meteor hurts next to nothing, and its long cast stood her still beside
            // Blood Lords in the Worldstone Keep (100% to 24% in two seconds, again and again).
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            // Not with a boss about: the fight steps away from those beside her instead (a Meteor's long cast beside a
            // Doom Knight, Infector of Souls on his way, was her last).
            || bot.Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)
            || (player.RightSkill != SkillId.Meteor && KeyFor(bot, SkillId.Meteor) is null)
            || bot.Enemies(player.Position, 3).Where(m => bot.Resistance(m, StatId.FireResist) < 95).ToList() is not { Count: > 0 } close)
            return false;
        CastMeteor(bot, player, player.Position);
        Bot.Log($"Meteor at her own feet: {string.Join(", ", close.Select(m => m.Class))} at arm's length.");
        return true;
    }

    /// <summary>
    /// A pack round her mercenary (three or more within 4 of him, not resisting fire almost fully, within 25 of her): a
    /// Meteor in their midst, as at her own feet (it does not hurt him). At most one every 3 s, shared with hers.
    /// </summary>
    private bool MeteorAtMercenary(Bot bot, MainPlayer player)
    {
        if (DateTime.UtcNow - _lastSelfMeteor < TimeSpan.FromSeconds(3)
            || MeteorBurning(bot)
            || !bot.CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(bot, SkillId.Meteor) is null)
            || bot.Reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= 25)
                .MinBy(m => m.Position.DistanceTo(player.Position)) is not { } mercenary
            || bot.Enemies(mercenary.Position, 4).Where(m => bot.Resistance(m, StatId.FireResist) < 95).ToList() is not { Count: >= 3 } pack)
            return false;
        var centre = new Point((int)Math.Round(pack.Average(m => m.Position.X)), (int)Math.Round(pack.Average(m => m.Position.Y)));
        CastMeteor(bot, player, centre);
        Bot.Log($"Meteor at the mercenary's pack: {string.Join(", ", pack.Select(m => m.Class))} round him.");
        return true;
    }

    public bool MeteorAt(Bot bot, MainPlayer player, Point at)
    {
        if (MeteorBurning(bot) || !bot.CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(bot, SkillId.Meteor) is null))
            return false;
        CastMeteor(bot, player, at);
        return true;
    }

    private void CastMeteor(Bot bot, MainPlayer player, Point at)
    {
        _lastSelfMeteor = DateTime.UtcNow;
        Select(bot, player, SkillId.Meteor);
        bot.Aim(player.Position, at, 0);
        bot.Input.RightClickStandingStill();
        // Until the cast is under way (at most 400 ms), so the next skill's key does not cut it short.
        var castBy = DateTime.UtcNow.AddMilliseconds(400);
        while (DateTime.UtcNow < castBy && bot.Player().IsIdle)
            Clock.Sleep(TimeSpan.FromMilliseconds(15), "ClassCombat.CastMeteor");
    }

    /// <summary>
    /// A Meteor of hers still falling or burning on the ground (missiles.txt meteor, meteorcenter, meteorfire...; only
    /// hers offline): one at a time, the next cast when its fire is out.
    /// </summary>
    private static bool MeteorBurning(Bot bot) =>
        bot.Reader.ReadMissiles().Any(m => m.Name is { } name && name.StartsWith("meteor", StringComparison.OrdinalIgnoreCase));

    // How often a burst clicks to cast.
    private const int CastClickMs = 40;

    // The attack skill to use now: of the class's skills that can be cast and selected (the right skill already, or
    // on a key), those the target does not resist almost fully; the strongest (the table's order) with at least 4
    // points (or as many as the best has). Null for the left skill.
    private SkillId? Choose(Bot bot, MainPlayer player, Monster? target = null)
    {
        // (The time of each part, for a slow attack start's line: none showed in run2254's 105 kills, so which part it is
        // when one comes is read here, not guessed.)
        var laps = System.Diagnostics.Stopwatch.StartNew();
        _chooseLaps = "";
        void Lap(string part) => _chooseLaps += $"{part} {laps.ElapsedMilliseconds} ms, ";
        if (AttackSkills.TryGetValue(player.Class, out var table))
        {
            var usable = table
                .Select((skill, order) => (Skill: skill, Order: order))
                .Where(s => bot.CanCast(player, s.Skill) && (player.RightSkill == s.Skill || KeyFor(bot, s.Skill) is not null))
                .Where(s => target is null || !Elements.TryGetValue(s.Skill, out var element) || bot.Resistance(target, element) < 95)
                .ToList();
            Lap("usable");
            if (usable.Any(s => s.Skill == SkillId.Meteor) && !MeteorFits(bot, target))
                usable.RemoveAll(s => s.Skill == SkillId.Meteor);
            Lap("Meteor");
            // The strongest skill (the table's order) once it has a few points: 4, or as many as the best has.
            int Points(SkillId skill) => player.Skills.TryGetValue(skill, out var points) ? points.Level : 0;
            // A pack round the target (three or more within 5): a skill that hits them all (Fire Ball's blast), with any
            // points in it; one at a time is too slow against a crowd.
            // (Also four or more within 10 of her: a crowd closing in from several sides was fought with Fire Bolt, one at
            // a time, because they were weak.)
            if (target is not null && (bot.Enemies(target.Position, 6).Count() >= 3 || bot.Enemies(player.Position, 10).Count() >= 4)
                && usable.Where(s => AreaSkills.Contains(s.Skill) && Points(s.Skill) > 0).OrderBy(s => s.Order).Select(s => (SkillId?)s.Skill).FirstOrDefault() is { } area)
                return area;
            Lap("pack");
            // A weak target (a normal monster or a minion more than 5 levels under her, little experience): the cheapest
            // skill with points that hurts it (Fire Bolt rather than Fire Ball): mana saved for what is a danger.
            if (target is { Type: MonsterType.Normal or MonsterType.Minion } && !bot.GivesExperience(player, target)
                && usable.Where(s => Points(s.Skill) > 0).OrderBy(s => bot.ManaCostOf(player, s.Skill)).Select(s => (SkillId?)s.Skill).FirstOrDefault() is { } cheap)
                return cheap;
            var most = usable.Select(s => Points(s.Skill)).DefaultIfEmpty(0).Max();
            var ready = usable.Where(s => Points(s.Skill) >= Math.Min(4, most)).OrderBy(s => s.Order).ToList();
            if (ready.Count > 0)
                return ready[0].Skill;
            if (target is not null && table.Any(s => player.Skills.ContainsKey(s)))
                return null; // every attack skill the character has is resisted: the left skill
        }

        // No table for the class, or nothing of it usable: the right skill when it is an attack that can be paid for.
        return player.RightSkill is not (SkillId.AttackSkill or SkillId.None) && bot.CanCast(player, player.RightSkill)
            ? player.RightSkill
            : null;
    }

    /// <summary>True when the attack on the monster now would be the left skill (the staff): no skill can or may be cast.</summary>
    public bool Melees(Bot bot, MainPlayer player, Monster target) => Choose(bot, player, target) is null;

    /// <summary>True when one of the class's attack skills can hurt the monster (it does not resist it almost fully).</summary>
    public bool CanHurt(Bot bot, MainPlayer player, Monster target) =>
        !AttackSkills.TryGetValue(player.Class, out var table)
        || table.Where(s => player.Skills.ContainsKey(s)).Any(s => !Elements.TryGetValue(s, out var element) || bot.Resistance(target, element) < 95);

    // (Stage 20: the library's SkillCaster.KeyFor; a forwarder until stage 69.)
    internal static int? KeyFor(Bot bot, SkillId skill) => bot.Caster.KeyFor(skill);

    /// <summary>
    /// The one list of skills the bot binds to hotkeys (stage 20 of docs/architecture.md, replacing the three of
    /// Bot.BindSkillKeys, the quests' town visit and D2_BIND): the class's attack skills, Teleport (the one way of moving
    /// that needs a skill today) and the Tome of Town Portal. A skill she does not have is skipped when bound.
    /// </summary>
    public static IReadOnlyList<SkillId> SkillsToBind(CharacterClass characterClass) =>
        SkillHotkeys.BindList(AttackSkillsOf(characterClass), [SkillId.Teleport]);

    /// <summary>The skill selected last, for the log.</summary>
    public SkillId? Selected => _selected;
}
