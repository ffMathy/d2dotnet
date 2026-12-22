#:package D2SSharp@0.0.24
#:property PublishAot=false
// Edits an offline Diablo II: Resurrected character save (.d2s) to set up a test scenario for the bot. Not part of the
// d2dotnet libraries, on purpose: the bot plays the game, it never writes its saves. See SKILL.md beside this file.
// Run: dotnet run .claude/skills/edit-save/edit-save.cs -- <command> <character> [args]
using System.Diagnostics;
using D2SSharp.Enums;
using D2SSharp.Model;

var folder = Environment.GetEnvironmentVariable("D2_SAVE_FOLDER") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "Diablo II Resurrected");
if (args.Length < 2)
    return Usage();
var command = args[0];
var name = args[1];
var file = Path.Combine(folder, name + ".d2s");
if (!File.Exists(file))
    return Fail($"No offline save {file} (an online character has none and is never edited).");

var bytes = File.ReadAllBytes(file);
var save = D2Save.Read(bytes);
if (!save.ToBytes().AsSpan().SequenceEqual(bytes))
    return Fail("This save does not read back byte for byte with D2SSharp: not editing it.");

var write = true;
switch (command)
{
    case "info":
        write = false;
        Info(save);
        break;
    case "gold": // gold <name> <inventory|stash> <amount>
        var where = Arg(2) switch { "inventory" => StatId.Gold, "stash" => StatId.StashGold, _ => throw Bad("gold takes inventory or stash") };
        var amount = long.Parse(Arg(3));
        var cap = where == StatId.Gold ? save.Character.Level * 10_000L : 2_500_000L; // the game's caps: 10,000 a level carried, 2.5 M in the stash
        if (amount < 0 || amount > cap)
            throw Bad($"{amount} is over the game's cap of {cap} there");
        save.Stats.SetStat(where, amount, 0);
        break;
    case "stat": // stat <name> <StatId> <value>: any player stat, by D2SSharp's StatId name (Strength, StatPoints, SkillPoints...)
        save.Stats.SetStat(Enum.Parse<StatId>(Arg(2), ignoreCase: true), long.Parse(Arg(3)), 0);
        break;
    case "reset-skills": // every skill point back to unspent
        var spent = save.Skills.SkillLevels.Sum(l => (int)l);
        Array.Clear(save.Skills.SkillLevels);
        save.Stats.SetStat(StatId.SkillPoints, save.Stats.GetStat(StatId.SkillPoints) + spent, 0);
        Console.WriteLine($"{spent} skill points given back.");
        break;
    case "respec": // respec <name> [normal|nightmare|hell|all]: Akara's free reset of skills and stats offered again
        foreach (var d in Difficulties(Arg(2, "all")))
            save.Quests.GetQuests(d).ActV.AkaraRespec = QuestFlags.None;
        break;
    case "quest": // quest <name> <difficulty> <act 1-5> <quest field, e.g. DenOfEvil> <reset|done>
        var quests = save.Quests.GetQuests(Enum.Parse<Difficulty>(Arg(2), ignoreCase: true));
        var act = Arg(3) switch { "1" => (object)quests.ActI, "2" => quests.ActII, "3" => quests.ActIII, "4" => quests.ActIV, "5" => quests.ActV, _ => throw Bad("act is 1 to 5") };
        var quest = act.GetType().GetProperty(Arg(4), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)
            ?? throw Bad($"no quest {Arg(4)} in act {Arg(3)}: {string.Join(", ", act.GetType().GetProperties().Select(f => f.Name))}");
        quest.SetValue(act, Arg(5) switch
        {
            "reset" => QuestFlags.None,
            "done" => QuestFlags.RewardGranted | QuestFlags.CompletedBefore,
            _ => throw Bad("reset or done"),
        });
        break;
    default:
        return Usage();
}

if (!write)
    return 0;
var backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet", "save-backups");
Directory.CreateDirectory(backups);
// The game writes the save every few seconds while the character is in a game, and would overwrite an edit made then. A write
// in the last 30 s that is not this tool's own (its time kept in a marker beside the backups) means the character is in one.
var marker = Path.Combine(backups, name + ".last-edit");
var lastWrite = File.GetLastWriteTimeUtc(file);
var ownWrite = File.Exists(marker) && File.ReadAllText(marker) == lastWrite.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
if (!ownWrite && Process.GetProcessesByName("D2R").Length > 0 && lastWrite > DateTime.UtcNow.AddSeconds(-30))
    return Fail("The game wrote this save in the last 30 s: the character is likely in a game, which would overwrite the edit. Leave the game first.");
var backup = Path.Combine(backups, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.d2s");
File.Copy(file, backup);
var edited = save.ToBytes();
if (!D2Save.VerifyChecksum(edited) || !D2Save.Read(edited).ToBytes().AsSpan().SequenceEqual(edited))
    return Fail("The edited save does not verify: nothing written.");
File.WriteAllBytes(file, edited);
File.WriteAllText(marker, File.GetLastWriteTimeUtc(file).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
Console.WriteLine($"Written {file} (backup {backup}).");
Info(D2Save.Read(edited));
return 0;

static void Info(D2Save s)
{
    Console.WriteLine($"{s.Character.Preview.Name}: level {s.Character.Level} {s.Character.Class}, version {s.Version}");
    Console.WriteLine($"Gold {s.Stats.GetStat(StatId.Gold)} carried, {s.Stats.GetStat(StatId.StashGold)} in the stash");
    Console.WriteLine($"Strength {s.Stats.GetStat(StatId.Strength)}, Dexterity {s.Stats.GetStat(StatId.Dexterity)}, Vitality {s.Stats.GetStat(StatId.Vitality)}, Energy {s.Stats.GetStat(StatId.Energy)}; unspent: {s.Stats.GetStat(StatId.StatPoints)} stat, {s.Stats.GetStat(StatId.SkillPoints)} skill");
    Console.WriteLine("Skills: " + string.Join(", ", s.Skills.SkillLevels.Select((l, i) => (l, i)).Where(x => x.l > 0).Select(x => $"#{s.Skills.GetSkillId(x.i)}={x.l}")));
    foreach (var d in Enum.GetValues<Difficulty>())
    {
        var q = s.Quests.GetQuests(d);
        var acts = new object[] { q.ActI, q.ActII, q.ActIII, q.ActIV, q.ActV };
        Console.WriteLine($"{d}: " + string.Join(" | ", acts.Select((a, i) => $"act {i + 1}: " + string.Join(" ", a.GetType().GetProperties()
            .Where(f => !f.Name.StartsWith("Unused") && !f.Name.Contains("Gossip"))
            .Select(f => $"{f.Name}={((QuestFlags)f.GetValue(a)! == QuestFlags.None ? "-" : ((QuestFlags)f.GetValue(a)!).HasFlag(QuestFlags.RewardGranted) || ((QuestFlags)f.GetValue(a)!).HasFlag(QuestFlags.CompletedBefore) ? "done" : "open")}")))));
    }
}

static IEnumerable<Difficulty> Difficulties(string which) =>
    which == "all" ? Enum.GetValues<Difficulty>() : [Enum.Parse<Difficulty>(which, ignoreCase: true)];

string Arg(int i, string? fallback = null) => i < args.Length ? args[i] : fallback ?? throw Bad($"missing argument {i}");

static ArgumentException Bad(string why) => new(why);

static int Fail(string why)
{
    Console.Error.WriteLine(why);
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("""
        edit-save <command> <character> [args]
          info                                  what the save holds (gold, stats, skills, quests by difficulty)
          gold <inventory|stash> <amount>       set their gold (caps: 10,000 a level carried, 2,500,000 stashed)
          stat <StatId> <value>                 set any player stat (Strength, StatPoints, SkillPoints, Experience...)
          reset-skills                          every skill point back to unspent
          respec [normal|nightmare|hell|all]    Akara's free respec offered again
          quest <difficulty> <act> <Quest> <reset|done>   e.g. quest Normal 1 DenOfEvil reset
        """);
    return 2;
}
