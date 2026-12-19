using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace D2Dotnet.Overlay;

// Moved verbatim from the SampleBot's Overlay.OverlayForm (the fonts, Draw and every Draw*, Panel, Bar, Tree) at stage 68
// of the architecture's migration. What it drew from the lines it kept (the quest, the step and why joined by \u0001, the
// status's pipe strings) it draws from the scene's typed parts; the drawing is unchanged.

/// <summary>
/// Draws an <see cref="OverlayScene"/>, in the game's own fonts when given: the text font (Formal436BT,
/// data/hd/ui/fonts/formal436bt.ttf) and the title font (Exocet, exocetblizzardot-medium.otf). The combined design
/// (proposals A, B and C): a quest strip along the top, a small chip under it (the quest, the step, life and mana, the
/// status), a halo round her (life and mana arcs, what she does now above her head), the monsters near her marked, the
/// last events at the bottom left, and the path as a trail of rings. The skills stand at the right, her items and the
/// mercenary's as the game's inventory has them where there is room, with the game's tooltip of the one the user's pointer is on.
/// Where each card goes, and how large it is drawn, is the <see cref="OverlayLayout"/>'s: round the game's own interface at
/// every size of the window.
/// </summary>
public sealed partial class OverlayRenderer : IDisposable
{
    private readonly System.Drawing.Text.PrivateFontCollection _fonts = new();
    private readonly List<nint> _fontMemory = [];
    private readonly Font _title;
    private readonly Font _font;
    private readonly Font _small;
    private readonly GlyphFont _letters;

    /// <summary>A renderer in the fonts of <paramref name="textFont"/> and <paramref name="titleFont"/> (Georgia without).</summary>
    public OverlayRenderer(byte[]? textFont = null, byte[]? titleFont = null)
    {
        var text = LoadFont(textFont);
        var title = LoadFont(titleFont) ?? text;
        _title = title is null ? Pixels("Georgia", 14.7f, FontStyle.Bold) : new Font(title, 16f, FontStyle.Regular, GraphicsUnit.Pixel);
        _font = text is null ? Pixels("Georgia", 13.3f) : new Font(text, 14.7f, FontStyle.Regular, GraphicsUnit.Pixel);
        _small = text is null ? Pixels("Georgia", 12f) : new Font(text, 12.7f, FontStyle.Regular, GraphicsUnit.Pixel);
        _letters = new GlyphFont(titleFont, _small.FontFamily);
    }

    // (In pixels of the cards' units, not points: the layout scales them with the window, not the screen's dpi.)
    private static Font Pixels(string family, float size, FontStyle style = FontStyle.Regular) => new(family, size, style, GraphicsUnit.Pixel);

    // A font from the game's files (kept in memory for as long as the overlay lives); null when it does not load
    // (an OpenType font with PostScript outlines does not: Exocet).
    private FontFamily? LoadFont(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return null;
        var before = _fonts.Families.Length;
        var memory = Marshal.AllocCoTaskMem(bytes.Length);
        _fontMemory.Add(memory);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        try
        {
            _fonts.AddMemoryFont(memory, bytes.Length);
        }
        catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
        {
            return null;
        }

        return _fonts.Families.Length > before ? _fonts.Families[^1] : null;
    }

    // The class of the character drawn this frame: the panel's texts, written with "she" and "her", in a man's words for a
    // man's class (the user, 19 December 2026: "The warlock is always a male character").
    private Game.CharacterClass? _class;

    private string Say(string text) => Game.Pronouns.Say(text, _class);

    /// <summary>Draws <paramref name="scene"/> on <paramref name="g"/>, a surface of <paramref name="size"/> (the client area's).</summary>
    public void Draw(Graphics g, Size size, OverlayScene scene)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(scene);
        _class = scene.Character?.Class;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var gold = Color.FromArgb(224, 184, 90);
        // What marks the world is drawn at the world's scale, the cards at the layout's.
        var world = (float)(size.Height / OverlayLayout.DesignHeight);
        DrawRoute(g, scene, world);
        DrawTeleports(g, scene, world);
        DrawEnemies(g, scene, world);
        DrawTargets(g, scene, world);
        var layout = OverlayLayout.Of(size, scene.Menus, scene.Me is { } me ? new Point(me.X, me.Y) : null, scene.Companions);
        DrawHalo(g, scene, (float)layout.Scale);
        var state = g.Save();
        g.ScaleTransform((float)layout.Scale, (float)layout.Scale);
        DrawStrip(g, layout, scene, gold);
        DrawTasks(g, layout, scene, gold);
        DrawChip(g, layout, scene, gold);
        DrawSkills(g, layout, scene, gold);
        DrawEvents(g, layout, scene);
        // (Last: they take what room the others leave.)
        DrawItems(g, layout, scene, gold);
        g.Restore(state);
        g.SmoothingMode = SmoothingMode.Default;
    }

    // The act's quests as segments along the top: done green, the next one gold, the rest dim.
    private void DrawStrip(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        if (scene.ActQuests is not { } q || q.Done.Count == 0 || layout.PlaceStrip(24) is not { } strip)
            return;
        using var shade = new LinearGradientBrush(new Rectangle(strip.X, 0, strip.Width, strip.Height + 1), Color.FromArgb(120, 10, 8, 6), Color.FromArgb(0, 10, 8, 6), 90f);
        g.FillRectangle(shade, strip);
        using var title = new SolidBrush(gold);
        g.DrawString(Say(OverlayText.Pretty(q.Act)), _font, title, strip.X + 4, 3);
        var left = strip.X + 4 + (int)g.MeasureString(OverlayText.Pretty(q.Act), _font).Width + 10;
        var right = strip.Right - 4;
        var segment = (right - left - 6 * (q.Done.Count - 1)) / q.Done.Count;
        var next = q.Done.ToList().IndexOf(false);
        for (var i = 0; i < q.Done.Count; i++)
        {
            var color = q.Done[i] ? Color.FromArgb(200, 111, 174, 111) : i == next ? Color.FromArgb(220, gold) : Color.FromArgb(70, 255, 255, 255);
            using var fill = new SolidBrush(color);
            g.FillRectangle(fill, left + i * (segment + 6), 10, segment, 5);
        }
    }

    // The tree of tasks, in a card of its own at the top of the screen's middle, under the name of the monster she aims at
    // (the game writes it there): the quest, then what she is at, outermost first, each a step further in than the one it is
    // part of, and the step she takes now at its tip; a task's text wraps (up to three lines) rather than being cut. A line
    // runs down from each task to the one inside it and turns into it. It grows downwards only, and nothing is placed under it:
    // in the left card it pushed her life, her facts and the wishes down and up as tasks began and ended (the user, 19 December
    // 2026: "in the center of the screen vertically aligned to the top, leaving space for what monster is being attacked. That way
    // it doesn't cause the rest of the UI to jump").
    private void DrawTasks(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        const int pad = 12, width = TasksWidth;
        var quest = OverlayText.Pretty(scene.Quest.Length > 0 ? scene.Quest : "starting");
        var tree = TreeRows(g, Levels(scene.Tasks), OverlayText.Short(scene.Step), width - 2 * pad);
        var height = pad + 24 + TreeHeight(tree) + pad - 4;
        var box = layout.PlaceTopMiddle(width, height);
        Panel(g, box, gold);
        using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        var y = box.Y + pad - 2;
        var inner = width - 2 * pad;
        using (var brush = new SolidBrush(gold))
            g.DrawString(Say(quest), _title, brush, new RectangleF(box.X + pad, y, inner, 24), format);
        y += 24;
        using var taskBrush = new SolidBrush(Color.FromArgb(225, 200, 180, 130));
        using var branch = new Pen(Color.FromArgb(170, 200, 160, 90), 1.5f);
        using var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord };
        for (var i = 0; i < tree.Count; i++)
        {
            var row = tree[i];
            var x = box.X + pad + row.Indent;
            if (i > 0)
            {
                // Down from the task it is part of, then into this one, at its first line's middle.
                var from = box.X + pad + tree[i - 1].Indent + Stem;
                var mid = y + row.LineHeight / 2f;
                g.DrawLine(branch, from, y - tree[i - 1].Height + tree[i - 1].LineHeight, from, mid);
                g.DrawLine(branch, from, mid, x - 3, mid);
            }

            g.DrawString(Say(row.Text), row.IsStep ? _font : _small, row.IsStep ? Brushes.WhiteSmoke : taskBrush,
                new RectangleF(x, y, inner - row.Indent, row.Height), wrap);
            y += row.Height;
        }
    }

    // The width of the card of the tree of tasks: wider than a side card, so its tasks wrap less.
    private const int TasksWidth = 560;

    // The chip: life and mana side by side, then the character's facts one to a line (level and area, gold, resistances as
    // four coloured figures), each cut short rather than wrapped. Its height changes only with what she is (the tasks are in
    // their own card), so the cards under it stay where they are.
    private void DrawChip(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        const int pad = 12, width = OverlayLayout.CardWidth;
        var character = scene.Character;
        IReadOnlyList<string> facts = character?.Facts ?? [];
        var height = pad + (scene.Vitals is null ? 0 : 24) + facts.Count * 19 + (scene.Rewards.Length > 0 ? 19 : 0) + (character is null ? 0 : 22)
                     + (character is null ? 0 : 22 + (character.UnspentStats + character.UnspentSkills > 0 ? 19 : 0)) + pad - 4;
        // (Whole or not at all; the one card that moves aside for a panel of the game's.)
        if (layout.Place(OverlaySide.Left, height, height, mayMove: true) is not { } box)
            return;
        Panel(g, box, gold);
        using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        var y = box.Y + pad - 2;
        var inner = width - 2 * pad;
        if (scene.Vitals is { } v)
        {
            var half = (inner - 10) / 2;
            Bar(g, box.X + pad, y + 4, half, 13, v.Life, Color.FromArgb(225, 176, 40, 40), "Life");
            Bar(g, box.X + pad + half + 10, y + 4, half, 13, v.Mana, Color.FromArgb(225, 52, 82, 200), "Mana");
            y += 24;
        }

        using var blue = new SolidBrush(Color.FromArgb(200, 205, 240));
        foreach (var fact in facts)
        {
            g.DrawString(Say(OverlayText.Pretty(fact)), _small, blue, new RectangleF(box.X + pad, y, inner, 19), format);
            y += 19;
        }

        if (scene.Rewards.Length > 0)
        {
            using var owed = new SolidBrush(gold);
            g.DrawString(Say(scene.Rewards), _small, owed, new RectangleF(box.X + pad, y, inner, 19), format);
            y += 19;
        }

        if (character is not null)
        {
            // Strength, dexterity, vitality, energy as the character screen has them (gear counted), what gear adds in
            // green; then any points not spent yet.
            string[] names = ["Str", "Dex", "Vit", "Ene"];
            var x = box.X + pad + 0f;
            using var label = new SolidBrush(Color.FromArgb(225, 215, 190));
            using var added = new SolidBrush(Color.FromArgb(120, 220, 100));
            var attributes = character.Attributes;
            for (var i = 0; i < 4; i++)
            {
                var (all, basic) = (attributes[i].Total, attributes[i].Base);
                var text = $"{names[i]} {all}";
                g.DrawString(Say(text), _small, label, x, y);
                var w = g.MeasureString(text, _small).Width;
                if (all > basic)
                {
                    var plus = $"+{all - basic}";
                    g.DrawString(Say(plus), _small, added, x + w - 4, y);
                    w += g.MeasureString(plus, _small).Width - 4;
                }

                x += Math.Max(82, w + 6);
            }

            y += 22;
            if (character.UnspentStats + character.UnspentSkills > 0)
            {
                using var gold2 = new SolidBrush(gold);
                g.DrawString(Say($"Unspent: {character.UnspentStats} stat, {character.UnspentSkills} skill points"), _small, gold2, box.X + pad, y);
                y += 19;
            }

            // Fire, cold, lightning, poison: each in its colour, red when below 0 (Nightmare and Hell take them down).
            Color[] colours = [Color.FromArgb(240, 130, 70), Color.FromArgb(120, 190, 255), Color.FromArgb(250, 225, 90), Color.FromArgb(120, 220, 100)];
            string[] resistNames = ["Fire", "Cold", "Light", "Poison"];
            var r = character.Resists;
            int[] resists = [r.Fire, r.Cold, r.Lightning, r.Poison];
            using var resistLabel = new SolidBrush(Color.FromArgb(160, 150, 130));
            g.DrawString(Say("Resist"), _small, resistLabel, box.X + pad, y);
            x = box.X + pad + 62f;
            for (var i = 0; i < 4; i++)
            {
                var value = resists[i];
                using var ink = new SolidBrush(value < 0 ? Color.FromArgb(255, 90, 80) : colours[i]);
                var text = $"{resistNames[i]} {value}";
                g.DrawString(Say(text), _small, ink, x, y);
                x += Math.Max(68, g.MeasureString(text, _small).Width + 8);
            }
        }
    }

    // The skill card in the top right corner: her class's skills with points, by tree (a heading each), every skill's level as
    // a bar and its figure, "27 (20 spent)": the points spent in the tree's colour, what items add to them in green.
    private void DrawSkills(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        if (scene.Character is not { Skills.Count: > 0 } character)
            return;
        var skills = character.Skills;
        const int pad = 12, width = OverlayLayout.CardWidth, row = 18, heading = 22;
        var trees = skills.GroupBy(s => (s.Page, s.Tree)).ToList();
        var height = pad + 22 + trees.Count * heading + skills.Count * row + pad - 4;
        if (layout.Place(OverlaySide.Right, height, height) is not { } box)
            return;
        var top = box.Y;
        Panel(g, box, gold);
        using var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        var y = top + pad - 2f;
        using var title = new SolidBrush(gold);
        using var added = new SolidBrush(Color.FromArgb(120, 220, 100));
        using var spentInk = new SolidBrush(Color.FromArgb(160, 150, 130));
        g.DrawString(Say($"Skills · {skills.Sum(s => s.Level)} points spent"), _title, title, box.X + pad, y);
        y += 22;
        using var nameInk = new SolidBrush(Color.FromArgb(235, 230, 215));
        using var dim = new SolidBrush(Color.FromArgb(55, 255, 255, 255));
        foreach (var tree in trees)
        {
            var (treeName, colour) = Tree(character.Class.ToString(), tree.Key.Page, tree.Key.Tree);
            using (var dot = new SolidBrush(colour))
            {
                g.FillEllipse(dot, box.X + pad, y + 7, 7, 7);
                g.DrawString(Say(treeName), _small, dot, box.X + pad + 12, y + 1);
            }

            using (var rule = new Pen(Color.FromArgb(60, colour), 1f))
                g.DrawLine(rule, box.X + pad + 12 + g.MeasureString(treeName, _small).Width + 4, y + 11, box.Right - pad, y + 11);
            y += heading;
            foreach (var skill in tree)
            {
                const int nameWidth = 150, figure = 102;
                g.DrawString(Say(OverlayText.Pretty(skill.Skill.ToString())), _small, nameInk, new RectangleF(box.X + pad + 12, y, nameWidth - 12, row), format);
                var barX = box.X + pad + nameWidth;
                var barWidth = width - 2 * pad - nameWidth - figure;
                var most = (float)Math.Max(20, skills.Max(s => s.Total));
                using var fill = new SolidBrush(Color.FromArgb(220, colour));
                g.FillRectangle(dim, barX, y + 6, barWidth, 7);
                g.FillRectangle(fill, barX, y + 6, barWidth * skill.Level / most, 7);
                g.FillRectangle(added, barX + barWidth * skill.Level / most, y + 6, barWidth * skill.Added / most, 7);
                g.DrawString(Say($"{skill.Total}"), _small, skill.Added > 0 ? added : skill.Level >= 20 ? title : Brushes.WhiteSmoke, barX + barWidth + 6, y);
                if (skill is { Added: > 0, Level: > 0 })
                    g.DrawString(Say($"({skill.Level} spent)"), _small, spentInk, barX + barWidth + 30, y);
                y += row;
            }
        }
    }

    /// <summary>
    /// A tree's name and colour: the sorceress's by skilldesc SkillPage (1 fire, 2 lightning, 3 cold); other classes
    /// by number, in gold. (Stage 42 of the architecture's migration: the name the game's for every class, given with the line
    /// (charstats' StrSkillTab: "Poison and Bone", "Offensive Auras"), the sorceress's colours kept; by number only
    /// when the game's tables have none.)
    /// </summary>
    public static (string Name, Color Colour) Tree(string characterClass, int page, string name) => (characterClass, page) switch
    {
        ("Sorceress", 1) => (name is { Length: > 0 } ? name : "Fire", Color.FromArgb(240, 120, 60)),
        ("Sorceress", 2) => (name is { Length: > 0 } ? name : "Lightning", Color.FromArgb(250, 220, 90)),
        ("Sorceress", 3) => (name is { Length: > 0 } ? name : "Cold", Color.FromArgb(110, 185, 255)),
        _ => (name is { Length: > 0 } ? name : $"Tree {page}", Color.FromArgb(224, 184, 90)),
    };

    // A dark panel with a thin gold edge and a brighter top line.
    private static void Panel(Graphics g, Rectangle box, Color gold)
    {
        using var back = new LinearGradientBrush(box, Color.FromArgb(170, 16, 13, 10), Color.FromArgb(135, 8, 7, 6), 90f);
        using var border = new Pen(Color.FromArgb(120, 150, 120, 70));
        using var crest = new Pen(Color.FromArgb(200, gold), 2f);
        g.FillRectangle(back, box);
        g.DrawRectangle(border, box);
        g.DrawLine(crest, box.X + 1, box.Y + 1, box.Right - 1, box.Y + 1);
    }

    // Three lines of the small font.
    /// <summary>The most levels the panel's tree of tasks shows, the step she takes now included.</summary>
    public const int MostLevels = 10;

    private const int TaskLine = 16, StepLine = 19, LevelIndent = 16, Stem = 5, MostLinesEach = 3;

    // A row of the tree: its text, how far in, its height (its lines), and its first line's.
    private sealed record TreeRow(string Text, int Indent, int Height, int LineHeight, bool IsStep);

    // The tree's rows, the step last, each measured at its width and wrapped to at most three lines.
    private List<TreeRow> TreeRows(Graphics g, IReadOnlyList<string?> tasks, string step, int inner)
    {
        var rows = new List<TreeRow>();
        for (var i = 0; i <= tasks.Count; i++)
        {
            var isStep = i == tasks.Count;
            var text = isStep ? step : tasks[i] is { } task ? OverlayText.Task(task) : "…";
            var indent = Math.Min(i, MostLevels - 1) * LevelIndent;
            var (font, line) = isStep ? (_font, StepLine) : (_small, TaskLine);
            // (Measured without GDI+'s padding: with it a single line measured over one and counted as two, and every row of
            // the tree stood a whole line apart from the next, 17 December 2026.)
            var lines = Math.Clamp((int)Math.Ceiling(g.MeasureString(text, font, inner - indent, StringFormat.GenericTypographic).Height / font.GetHeight(g) - 0.25), 1, MostLinesEach);
            rows.Add(new TreeRow(text, indent, line + (lines - 1) * (int)Math.Ceiling(font.GetHeight(g)), line, isStep));
        }

        return rows;
    }

    // The tree's room: its rows, never less than three tasks' and the step's (the panel keeps its size while they change).
    private static int TreeHeight(IReadOnlyList<TreeRow> rows) => Math.Max(rows.Sum(r => r.Height), 3 * TaskLine + StepLine);

    // The tasks shown, outermost first: all of them when the tree is at most MostLevels deep with the step; else the outermost
    // (the quest), a null for the ones left out, and the innermost.
    internal static IReadOnlyList<string?> Levels(IReadOnlyList<string> tasks)
    {
        var room = MostLevels - 1;
        if (tasks.Count <= room)
            return tasks;
        return [tasks[0], null, .. tasks.Skip(tasks.Count - (room - 2))];
    }

    // Round her: life (left) and mana (right) as arcs, and what she does now above her head.
    private void DrawHalo(Graphics g, OverlayScene scene, float scale)
    {
        if (scene.Me is not { } me || scene.Vitals is not { } v)
            return;
        var state = g.Save();
        g.TranslateTransform(me.X, me.Y);
        g.ScaleTransform(scale, scale);
        const int r = 46;
        var rect = new Rectangle(-r, -r - 30, 2 * r, 2 * r);
        using var track = new Pen(Color.FromArgb(50, 255, 255, 255), 4f);
        using var life = new Pen(Color.FromArgb(220, 196, 60, 60), 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var mana = new Pen(Color.FromArgb(220, 74, 100, 216), 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        // Two arcs of 140 degrees from the bottom up: life on her left, mana on her right.
        g.DrawArc(track, rect, 110, 140);
        g.DrawArc(track, rect, 290, 140);
        if (v.Life > 0)
            g.DrawArc(life, rect, 110, 140f * Math.Clamp(v.Life, 0, 100) / 100);
        if (v.Mana > 0)
            g.DrawArc(mana, rect, 70, -140f * Math.Clamp(v.Mana, 0, 100) / 100);
        var intent = OverlayText.Short(scene.Step);
        if (intent.Length > 0)
        {
            var size = g.MeasureString(intent, _small);
            var at = new PointF(-size.Width / 2, rect.Top - size.Height - 4);
            using var back = new SolidBrush(Color.FromArgb(110, 12, 10, 8));
            g.FillRectangle(back, at.X - 6, at.Y - 1, size.Width + 12, size.Height + 2);
            g.DrawString(Say(intent), _small, Brushes.White, at);
        }

        g.Restore(state);
    }

    // The monsters near her: a small red ring on each.
    private static void DrawEnemies(Graphics g, OverlayScene scene, float scale)
    {
        using var mark = new Pen(Color.FromArgb(200, 230, 90, 60), 2f * scale);
        foreach (var (x, y) in scene.Enemies)
            g.DrawEllipse(mark, x - 7 * scale, y - 4 * scale, 14 * scale, 8 * scale);
    }

    // The last few events, newest at the bottom, each with its kind's dot, whole: a long one wraps onto as many lines as it
    // needs, never cut short, and no time is shown (the user's ask of 2026-12-15: "Make it support longer lines ... Don't
    // show the timestamps ... allow text wrapping to multiple lines"). The newest are kept when they do not all fit.
    private void DrawEvents(Graphics g, OverlayLayout layout, OverlayScene scene)
    {
        var events = scene.Events.Where(e => scene.Now - e.At < TimeSpan.FromMinutes(2)).ToArray();
        const int width = OverlayLayout.CardWidth, row = 18, pad = 8, gap = 3;
        // (The room of two lines each is kept, so the items do not move as events come and go.)
        if (layout.Place(OverlaySide.Left, EventRows * row + 2 * pad, 2 * pad + row, fromBottom: true) is not { } room || events.Length == 0)
            return;
        var textWidth = width - 2 * pad - 14;
        using var wrap = new StringFormat { Trimming = StringTrimming.None };
        var heights = events.Select(e => Math.Max(row, (int)Math.Ceiling(g.MeasureString(OverlayText.Words(e.Text), _small, textWidth, wrap).Height))).ToArray();
        var (first, used) = (events.Length, 0);
        while (first > 0 && used + heights[first - 1] + (used > 0 ? gap : 0) <= room.Height - 2 * pad)
            used += heights[--first] + (used > 0 ? gap : 0);
        if (first == events.Length)
            return;
        var height = used + 2 * pad;
        var box = room with { Y = room.Bottom - height, Height = height };
        using var back = new SolidBrush(Color.FromArgb(95, 12, 10, 8));
        g.FillRectangle(back, box);
        var y = (float)box.Y + pad;
        for (var i = first; i < events.Length; i++)
        {
            var (_, text, color) = events[i];
            using var dot = new SolidBrush(color);
            g.FillEllipse(dot, box.X + pad, y + 5, 8, 8);
            using var ink = new SolidBrush(Color.FromArgb(235, color.R / 2 + 120, color.G / 2 + 120, color.B / 2 + 120));
            g.DrawString(Say(OverlayText.Words(text)), _small, ink, new RectangleF(box.X + pad + 14, y, textWidth, heights[i]), wrap);
            y += heights[i] + gap;
        }
    }

    // The rows of the small font the events' card keeps room for: two for each event.
    private const int EventRows = 2 * Contributors.EventFeed.Most;

    // A bar filled to the percent, its label and percent on it.
    private void Bar(Graphics g, int x, int y, int width, int height, int percent, Color fill, string label)
    {
        using var empty = new SolidBrush(Color.FromArgb(150, 30, 26, 22));
        using var full = new SolidBrush(fill);
        using var edge = new Pen(Color.FromArgb(90, 200, 170, 110));
        g.FillRectangle(empty, x, y, width, height);
        g.FillRectangle(full, x, y, width * Math.Clamp(percent, 0, 100) / 100, height);
        g.DrawRectangle(edge, x, y, width, height);
        using var text = new SolidBrush(Color.FromArgb(240, 245, 238, 220));
        using var font = new Font(_small.FontFamily, 10.7f, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString(Say(label), font, text, x + 4, y);
        var percentText = $"{percent}%";
        g.DrawString(Say(percentText), font, text, x + width - g.MeasureString(percentText, font).Width - 3, y);
    }

    // Where she is headed: a small gold ring every third step of the path (three subtiles apart), the destination an
    // X; the rings fade towards the end so the way reads as a trail.
    private static void DrawRoute(Graphics g, OverlayScene scene, float s)
    {
        var route = scene.Route;
        if (route.Count < 2)
            return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 3; i < route.Count - 1; i += 3)
        {
            var alpha = 220 - 120 * i / route.Count;
            using var ring = new Pen(Color.FromArgb(alpha, 225, 190, 90), 2f * s);
            g.DrawEllipse(ring, route[i].X - 5 * s, route[i].Y - 3 * s, 10 * s, 6 * s);
        }

        var (ex, ey) = route[^1];
        using var cross = new Pen(Color.FromArgb(235, 240, 200, 80), 3f * s);
        g.DrawLine(cross, ex - 8 * s, ey - 8 * s, ex + 8 * s, ey + 8 * s);
        g.DrawLine(cross, ex - 8 * s, ey + 8 * s, ex + 8 * s, ey - 8 * s);
        g.SmoothingMode = SmoothingMode.Default;
    }

    // The teleport path: violet lines from her through each landing, a diamond at each, the last one larger.
    private static void DrawTeleports(Graphics g, OverlayScene scene, float scale)
    {
        var teleports = scene.Teleports;
        if (teleports.Count < 2)
            return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(Color.FromArgb(200, 170, 120, 255), 2f * scale) { DashStyle = DashStyle.Dash };
        using var mark = new Pen(Color.FromArgb(235, 200, 160, 255), 2.5f * scale);
        for (var i = 1; i < teleports.Count; i++)
        {
            var (ax, ay) = teleports[i - 1];
            var (bx, by) = teleports[i];
            g.DrawLine(line, ax, ay, bx, by);
            var r = (i == teleports.Count - 1 ? 9 : 6) * scale;
            g.DrawPolygon(mark, [new PointF(bx, by - r), new PointF(bx + r, by), new PointF(bx, by + r), new PointF(bx - r, by)]);
        }

        g.SmoothingMode = SmoothingMode.Default;
    }

    /// <summary>Lets the fonts go.</summary>
    public void Dispose()
    {
        DisposeItems();
        _title.Dispose();
        _font.Dispose();
        _small.Dispose();
        _fonts.Dispose();
        foreach (var memory in _fontMemory)
            Marshal.FreeCoTaskMem(memory);
    }
}
