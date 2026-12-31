using System.Text.RegularExpressions;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;

namespace PickAFight;

public enum Kind { Raid, Unit, Boss }

/// <summary>One thing the player can send: a vanilla raid, one kind of fighter, or a boss with the people of his home. Squads holds our own copies' record
/// ids with their weights, Leaders the game's ids of the named ones.</summary>
public sealed record Choice(string Id, string Name, string Faction, int Size, Kind Kind, IReadOnlyList<string> Leaders, IReadOnlyList<(string Template, int Weight)> Squads);

/// <summary>Reads the raids and fighters out of whatever game data is loaded, other mods' included. Nothing of the game's is shipped with us.</summary>
public static class Catalog
{
    public const string Prefix = "pickafight-", ArmyA = "army-a-PickAFight.mod", ArmyB = "army-b-PickAFight.mod";
    /// <summary>Our game starts: alone to watch, or with ten veterans.</summary>
    public const string StartWatch = "start-watch-PickAFight.mod", StartFight = "start-fight-PickAFight.mod";
    /// <summary>Skinner's Crawl: flat, and further from any town than a fight needs.</summary>
    public const int FieldX = -12096, FieldZ = 4608;
    /// <summary>The game's own "Military Assault Town": attack enemies, break the gates.</summary>
    public const string AssaultPackage = "14544-gamedata.base";
    /// <summary>How many fighters of one kind make a squad.</summary>
    public const int UnitSquad = 20;

    static readonly Regex Visit = new("visit|tax ?man|tax collector|welcome|tribute|check in|mercs for hire", RegexOptions.IgnoreCase);
    static readonly Regex Template = new("^(FORCES|BASE)|UNFINISHED|DISCARD");

    public static string CopyOf(string squad) => Prefix + "squad-" + squad;
    public static string LeaderOf(string leader) => Prefix + "leader-" + leader;
    public static string UnitOf(string fighter) => Prefix + "unit-" + fighter;

    /// <summary>The attacks among the game's campaigns, one for each faction, title and size.</summary>
    public static List<Choice> Raids(GameDatabase db)
    {
        var owner = new Dictionary<string, GameRecord>(StringComparer.Ordinal);
        foreach (var f in db.OfType(FcsRecordType.Faction).OrderBy(f => f.StringId, StringComparer.Ordinal))
            foreach (var c in f.GetReferences("campaigns")) owner.TryAdd(c.TargetStringId, f);

        var found = new Dictionary<string, Choice>(StringComparer.Ordinal);
        foreach (var r in db.OfType(FcsRecordType.FactionCampaign).OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            var c = CampaignData.From(db, r, false);
            // The names other languages don't change decide what is a raid.
            string text = r.BaseName + " " + c.DisplayName;
            if ((int)c.Key != 0 || !c.IsHostile || c.NumForces <= 0 || c.DisplayName.Length == 0 || Template.IsMatch(r.BaseName)) continue;
            if (Visit.IsMatch(text) && !c.DisplayName.Contains("Assault") && !c.DisplayName.Contains("Evasion")) continue;

            var squads = c.SquadsToUse.Where(s => db.Find(s.Id) is { Type: FcsRecordType.SquadTemplate }).ToList();
            if (squads.Count == 0) continue;
            var faction = owner.GetValueOrDefault(r.StringId) ?? (c.FactionOverride is { } o ? db.Find(o) : null)
                ?? squads.Select(s => db.Find(s.Id)!.FirstTarget("faction") is { } t ? db.Find(t) : null).FirstOrDefault(f => f is not null);
            string who = faction?.Name ?? "Nobody's";
            var list = squads.GroupBy(s => s.Id).Select(g => (CopyOf(g.Key), Math.Max(1, g.Max(s => s.V0)))).ToList();
            var leaders = c.SpecialLeaders.Where(l => db.Find(l) is { Type: FcsRecordType.Character or FcsRecordType.AnimalCharacter }).ToList();
            // Several campaigns are the same raid to the player, sent for different reasons: their squads are put together.
            string key = $"{who}|{c.DisplayName.Trim()}|{c.NumForces}";
            if (found.TryGetValue(key, out var same))
                found[key] = same with { Leaders = [.. same.Leaders.Union(leaders)], Squads = [.. same.Squads.Concat(list).GroupBy(s => s.Item1).Select(g => (g.Key, g.Max(s => s.Item2)))] };
            else found[key] = new Choice(r.StringId, c.DisplayName.Trim(), who, c.NumForces, Kind.Raid, leaders, list);
        }
        return [.. found.Values.OrderBy(c => c.Faction, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Size)];
    }

    static readonly string[] MemberLists = ["leader", "squad", "squad2", "choosefrom list", "animals", "animals2"];
    /// <summary>Who counts as a boss: someone the game has only one of, at home somewhere, with at least this much skill at arms.</summary>
    const float BossSkill = 40;
    /// <summary>The Bugmaster's home lists nobody but him. These are the wild spiders found around it: some fifty Skin Spiders and nine Blood Spiders were
    /// within 3,000 units on the bench.</summary>
    static readonly Dictionary<string, (string Squad, int Count)[]> Wild = new(StringComparer.Ordinal)
        { ["50995-rebirth.mod"] = [("51361-rebirth.mod", 1), ("43878-rebirth.mod", 4), ("50320-rebirth.mod", 1)] };

    /// <summary>The bosses at home, each with everybody who lives there and fights. One for each place, named for the one with the highest bounty, then the best fighter.</summary>
    public static List<Choice> Bosses(GameDatabase db)
    {
        var danger = new Danger(db);
        var towns = db.OfType(FcsRecordType.Town).OrderBy(t => t.StringId, StringComparer.Ordinal).ToList();
        // What a town turns into later only counts for a boss who has no home before that.
        var later = towns.SelectMany(t => t.GetReferences("override town")).Select(r => r.TargetStringId).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal); var found = new List<Choice>();
        foreach (var town in towns.OrderBy(t => later.Contains(t.StringId)))
        {
            if (town.FirstTarget("faction") is not { } fid || db.Find(fid) is not { } faction) continue;
            // The game's own table: the faction's homes and then the town's, the first of each counting.
            var homes = (town.GetBool("residents override") ? [] : faction.GetReferences("residents")).Concat(town.GetReferences("residents"))
                .DistinctBy(r => r.TargetStringId).Where(r => r.Values.Value0 > 0).Select(r => (Squad: db.Find(r.TargetStringId), Count: r.Values.Value0))
                .Where(h => h.Squad is { Type: FcsRecordType.SquadTemplate }).ToList();
            var boss = homes.SelectMany(h => Members(h.Squad!)).Where(m => m.GetBool("unique") && !seen.Contains(m.StringId))
                .Select(m => (Who: m, Skill: danger.Skill(m))).Where(m => m.Skill >= BossSkill).OrderByDescending(m => m.Who.GetInt("bounty amount")).ThenByDescending(m => m.Skill).ThenBy(m => m.Who.StringId, StringComparer.Ordinal).FirstOrDefault().Who;
            if (boss is null) continue;

            var named = new List<string> { boss.StringId }; var squads = new List<(string, int)>(); double size = 0;
            foreach (var (squad, count) in homes)
            {
                var members = Members(squad!).ToList();
                var uniques = members.Where(m => m.GetBool("unique")).Select(m => m.StringId).ToList();
                // Shops, bars and workers stay out of it, unless a boss is among them.
                if (!uniques.Any(u => danger.Skill(db.Find(u)!) >= BossSkill) && (squad!.GetBool("is trader") || !members.Any(Fights))) continue;
                named.AddRange(uniques.Except(named));
                double people = danger.People(squad!.StringId);
                if (people - uniques.Count > .01) squads.Add((CopyOf(squad.StringId), count));
                size += people * count;
            }
            foreach (var (squad, count) in Wild.GetValueOrDefault(town.StringId, []))
                if (db.Find(squad) is { Type: FcsRecordType.SquadTemplate }) { squads.Add((CopyOf(squad), count)); size += danger.People(squad) * count; }
            seen.UnionWith(named);
            found.Add(new Choice(town.StringId, $"{boss.Name.Trim()} at {town.Name.Split('(')[0].Trim()}", faction.Name, Math.Clamp((int)Math.Round(size), 1, Rules.MostFighters), Kind.Boss, named,
                [.. squads.GroupBy(s => s.Item1).Select(g => (g.Key, g.Sum(s => s.Item2)))]));
        }
        return [.. found.OrderBy(c => c.Faction, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal)];

        IEnumerable<GameRecord> Members(GameRecord squad) => MemberLists.SelectMany(l => squad.GetReferences(l)).Select(r => db.Find(r.TargetStringId))
            .Where(m => m is { Type: FcsRecordType.Character or FcsRecordType.AnimalCharacter }).Select(m => m!);
        // The game's classes for a shopkeeper and a civilian.
        static bool Fights(GameRecord m) => m.Type == FcsRecordType.AnimalCharacter || m.GetInt("NPC class") is not (3 or 4);
    }

    /// <summary>Every kind of fighter that any squad uses. Uniques are left out: their death would be for good.</summary>
    public static List<Choice> Units(GameDatabase db)
    {
        var who = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        foreach (var t in db.OfType(FcsRecordType.SquadTemplate))
        {
            if (t.StringId.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            string f = t.FirstTarget("faction") is { } id && db.Find(id) is { } fr ? fr.Name : "";
            foreach (string list in (string[])["leader", "squad", "squad2", "choosefrom list", "animals", "animals2"])
                foreach (var e in t.GetReferences(list))
                {
                    if (!who.TryGetValue(e.TargetStringId, out var fs)) who[e.TargetStringId] = fs = new(StringComparer.Ordinal);
                    fs[f] = fs.GetValueOrDefault(f) + 1;
                }
        }
        var units = new List<Choice>();
        foreach (var (id, fs) in who)
        {
            if (db.Find(id) is not { } r || r.Type is not (FcsRecordType.Character or FcsRecordType.AnimalCharacter) || r.GetBool("unique")) continue;
            string f = fs.Where(p => p.Key.Length > 0).OrderByDescending(p => p.Value).Select(p => p.Key).FirstOrDefault() ?? "Others";
            units.Add(new Choice(id, r.Name.Trim(), f, UnitSquad, Kind.Unit, [], [(UnitOf(id), 1)]));
        }
        return [.. units.OrderBy(c => c.Faction, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal)];
    }
}
