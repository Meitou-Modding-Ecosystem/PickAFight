using Meitou.Modding;
using Meitou.Simulation;

namespace PickAFight;

/// <summary>What to fight, as the window or the console asks. People 0: the raid's own size.</summary>
public sealed record Ask(Choice Army, int People, bool AtBase, int Side)
{
    /// <summary>The army they fight instead of you.</summary>
    public Choice? Army2 { get; init; }
    public int People2 { get; init; }
    /// <summary>Your squad fights on the second army's side. False: both leave you alone.</summary>
    public bool Join { get; init; }
    /// <summary>It is a round of the gauntlet, and counts for it.</summary>
    public bool Round { get; init; }
}

/// <summary>Begin a gauntlet.</summary>
public sealed record AskGauntlet(bool AtBase, int Side, Rounds What = Rounds.All);

public enum Rounds { All, Raids, Bosses }

/// <summary>How far the gauntlet is. Queue is never changed once made.</summary>
public sealed record GauntletView(IReadOnlyList<Choice?> Queue, int Round, int Won, int Lost, int Skipped, bool AtBase, int Side, double Seconds)
{
    public bool Done => Round >= Queue.Count;
    public Choice? Next => Done ? null : Queue[Round];
}

/// <summary>One line of the results: a fighter with the people it put down.</summary>
public sealed record Killer(string Name, bool Ours, bool SideB, int Downed, int Killed, CharacterId Id);

/// <summary>What a clan on a clans server has: its base and its own gauntlet.</summary>
public sealed record Side(int Faction, string? Base, GauntletView? Run);

/// <summary>What the window shows of the fight. Phase: "", "Arriving", "Fighting", "Over", "Cleaning".</summary>
public sealed record FightView(string Phase, string Title, string Where, int Total, int Standing, int Dead, int OurTotal, int OurStanding, int OurDead,
    string Winner, double Seconds, string Note, IReadOnlyList<Killer> Top, bool CanRematch, string? Base,
    string NameA = "Them", string NameB = "You", bool Battlefield = false, GauntletView? Gauntlet = null, bool IsRound = false)
{
    /// <summary>Who asked for it, when more than one plays.</summary>
    public string By { get; init; } = "";
    /// <summary>A battlefield game with no fight yet: the window opens by itself.</summary>
    public bool Fresh { get; init; }
    /// <summary>The world takes no fights: a clans server whose owner has them off.</summary>
    public bool Closed { get; init; }
    public bool Clans { get; init; }
    /// <summary>The server's owner lets clans fight at their own base only.</summary>
    public bool OnlyBase { get; init; }
    /// <summary>The most fighters on a side. 0: the mod's own limit.</summary>
    public int Most { get; init; }
    /// <summary>On a clans server, the faction whose fight and note this is.</summary>
    public int Clan { get; init; } = -1;
    /// <summary>On a clans server, every clan with somebody there.</summary>
    public IReadOnlyList<Side> Sides { get; init; } = [];
    /// <summary>The fight is another clan's.</summary>
    public bool Taken { get; init; }

    /// <summary>The same as one clan sees it. The world sends one for everybody.</summary>
    public FightView As(int faction)
    {
        if (!Clans) return this;
        var side = Sides.FirstOrDefault(s => s.Faction == faction); bool mine = Clan == faction;
        return this with { Base = side?.Base, Gauntlet = side?.Run, IsRound = IsRound && mine, Taken = Phase != "" && !mine, Note = mine ? Note : "" };
    }

    /// <summary>The army, and the one it fights when that isn't you.</summary>
    public Choice? A { get; init; }
    public Choice? B { get; init; }

    /// <summary>Which running game made this, so that a joined player's can tell it isn't its own.</summary>
    public int Host { get; init; }
    public static readonly int Here = Random.Shared.Next(1, int.MaxValue);

    public static readonly FightView None = new("", "", "", 0, 0, 0, 0, 0, 0, "", 0, "", [], false, null);
}

/// <summary>Every fight there is, and the way from the window to the world. In a co-op game the world is on the server.</summary>
public sealed class Desk(IReadOnlyList<Choice> raids, IReadOnlyList<Choice> units, IReadOnlyList<Choice> bosses, Danger danger)
{
    public IReadOnlyList<Choice> Raids { get; } = raids;
    public IReadOnlyList<Choice> Units { get; } = units;
    public IReadOnlyList<Choice> Bosses { get; } = bosses;
    public IReadOnlyList<Choice> Of(Kind kind) => kind switch { Kind.Raid => Raids, Kind.Boss => Bosses, _ => Units };
    public Choice? Find(string id) => Raids.Concat(Bosses).Concat(Units).FirstOrDefault(c => c.Id == id);
    readonly Choice[] _all = [.. raids, .. bosses, .. units];
    readonly Dictionary<string, ushort> _numbers = raids.Concat(bosses).Concat(units).Select((c, i) => (c.Id, i)).DistinctBy(p => p.Id).ToDictionary(p => p.Id, p => (ushort)p.i);
    /// <summary>A fight's place in the lists, for the wire. The last number is none.</summary>
    public ushort Number(Choice? c) => c is not null && _numbers.TryGetValue(c.Id, out ushort n) ? n : ushort.MaxValue;
    public Choice? At(int number) => number < _all.Length ? _all[number] : null;

    /// <summary>What the window showed last, who is selected and where the camera looks. The window's thread only.</summary>
    public FightView View { get; set; } = FightView.None;
    public CharacterId Lead { get; set; } = CharacterId.None;
    public System.Numerics.Vector3 Look { get; set; }
    public Action<SimCommand>? Send { get; set; }
    public Func<long>? Tick { get; set; }
    /// <summary>Whether the loaded save had the mod. Null for a new game and on somebody's server, where nobody can tell.</summary>
    public bool? PlayedBefore { get; set; }
    public void Press(Verb verb, Ask? ask = null, AskGauntlet? run = null) =>
        Send?.Invoke(new Press(verb) { Tick = Tick?.Invoke() ?? 0, Ask = ask, Run = run, Lead = Lead, X = Look.X, Z = Look.Z });
    readonly List<Choice> _order = danger.Order(raids.Concat(bosses), false), _led = danger.Order(raids.Concat(bosses), true);
    /// <summary>Easiest to hardest. On the battlefield the raids' named leaders count too, and a boss always does.</summary>
    public IReadOnlyList<Choice> Order(bool leaders, Rounds what = Rounds.All) =>
        [.. (leaders ? _led : _order).Where(c => what == Rounds.All || (c.Kind == Kind.Boss) == (what == Rounds.Bosses))];

    readonly Dictionary<bool, double[]> _steps = [];
    readonly Dictionary<(string, int, bool), int> _levels = [];
    /// <summary>One to five: how an army of this size stands among all the raids and bosses. The window's thread only.</summary>
    public int Level(Choice c, int people, bool leaders)
    {
        if (_levels.TryGetValue((c.Id, people, leaders), out int had)) return had;
        if (!_steps.TryGetValue(leaders, out var all)) _steps[leaders] = all = [.. Order(leaders).Select(o => danger.Hardness(o, leaders))];
        double hard = danger.Hardness(c with { Size = Math.Max(1, people) }, leaders);
        double under = all.Count(h => h < hard - 1e-9) / (double)Math.Max(1, all.Length);
        return _levels[(c.Id, people, leaders)] = under >= .9 ? 5 : under >= .7 ? 4 : under >= .45 ? 3 : under >= .2 ? 2 : 1;
    }

    public string Typed(ConsoleCommandContext on)
    {
        var a = on.Arguments;
        (Lead, Look) = (on.Selected.Count > 0 ? on.Selected[0] : CharacterId.None, on.Target);
        View = (on.Snapshot.Extra<FightView>() ?? FightView.None).As(on.Snapshot.Viewer.Faction);
        string first = a.Count > 0 ? a[0].ToLowerInvariant() : "status";
        if (first is "clean" or "rematch") { Press(first == "clean" ? Verb.Clean : Verb.Rematch); return "asked"; }
        // gauntlet base|squad <side>, or gauntlet next|skip|stop
        if (first == "gauntlet" && a.Count == 2 && a[1] is "next" or "skip" or "stop") { Press(a[1] switch { "next" => Verb.Next, "skip" => Verb.Skip, _ => Verb.Stop }); return "asked"; }
        if (first == "gauntlet" && a.Count is 3 or 4 && a[1] is "base" or "squad" && Array.FindIndex(Rules.Sides, s => s.Equals(a[2], StringComparison.OrdinalIgnoreCase)) is >= 0 and var way)
        {
            Press(Verb.Gauntlet, run: new AskGauntlet(a[1] == "base", way, a.Count < 4 ? Rounds.All : a[3] == "bosses" ? Rounds.Bosses : Rounds.Raids));
            return "asked: a gauntlet";
        }
        // The rating, for the bench: every raid with its makeup, or some fighters by record id.
        if (first == "order") return string.Join('\n', Order(a.Count > 1).Select((c, i) => $"{i + 1}|{c.Name}|{c.Faction}|{c.Size}|{danger.Hardness(c, a.Count > 1):0}"));
        if (first == "rate" && a.Count > 1)
            return string.Join('\n', Units.Where(u => u.Name == string.Join(' ', a.Skip(1))).Select(u => danger.Of(u.Id) is { } w ? FormattableString.Invariant($"{u.Name}|{w.Hurt:0.00}|{w.Holds:0.0}|{(w.Fists ? 1 : 0)}|{(w.Animal ? 1 : 0)}") : ""));
        if (first is "rate" or "rateboss")
            return string.Join('\n', (first == "rate" ? Raids : Bosses).Select((c, i) => $"{i}|{c.Name}|{c.Faction}|{c.Size}|" + string.Join(';', danger.Makeup(c).Select(m => FormattableString.Invariant($"{m.Share:0.000},{m.Name},{m.Worth.Hurt:0.00},{m.Worth.Holds:0.0},{(m.Worth.Fists ? 1 : 0)},{(m.Worth.Animal ? 1 : 0)}")))));
        if (first == "list")
        {
            string text = string.Join(' ', a.Skip(1));
            var rows = Raids.Select((c, i) => $"raid {i}: {c.Faction} / {c.Name} ({c.Size})").Concat(Bosses.Select((c, i) => $"boss {i}: {c.Faction} / {c.Name} ({c.Size})")).Concat(Units.Select((c, i) => $"unit {i}: {c.Faction} / {c.Name}"));
            return string.Join('\n', rows.Where(r => r.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(200));
        }
        if (first is "raid" or "boss" or "unit" && a.Count == 5 && int.TryParse(a[1], out int n) && int.TryParse(a[2], out int people) && people >= 0
            && a[3] is "base" or "squad" && Array.FindIndex(Rules.Sides, s => s.Equals(a[4], StringComparison.OrdinalIgnoreCase)) is >= 0 and var side)
        {
            var from = List(first)!;
            if (n < 0 || n >= from.Count) return "no such number: see 'pickafight list'";
            Press(Verb.Fight, new Ask(from[n], people, a[3] == "base", side));
            return $"asked: {from[n].Faction} / {from[n].Name}";
        }
        // versus raid|unit <number> <people> raid|unit <number> <people> watch|join <side>
        if (first == "versus" && a.Count == 9 && Army(a[1], a[2]) is { } one && Army(a[4], a[5]) is { } other && int.TryParse(a[3], out int p1) && int.TryParse(a[6], out int p2)
            && p1 >= 0 && p2 >= 0 && a[7] is "watch" or "join" && Array.FindIndex(Rules.Sides, s => s.Equals(a[8], StringComparison.OrdinalIgnoreCase)) is >= 0 and var from1)
        {
            Press(Verb.Fight, new Ask(one, p1, false, from1) { Army2 = other, People2 = p2, Join = a[7] == "join" });
            return $"asked: {one.Name} against {other.Name}";
        }
        var v = View;
        return first == "status" ? (v.Clans ? $"clans, {(v.Closed ? "off" : v.OnlyBase ? "own base only" : "everything")}, most {v.Most}, base {v.Base ?? "none"}{(v.Taken ? $", taken by {v.By}" : "")} | " : "") + $"{(v.Phase == "" ? "no fight" : v.Phase)} {v.Title} {v.Where}: {v.Standing} standing, {v.Total - v.Standing - v.Dead} down, {v.Dead} dead of {v.Total}; "
            + $"{v.NameB} {v.OurStanding} standing, {v.OurTotal - v.OurStanding - v.OurDead} down, {v.OurDead} dead of {v.OurTotal}; winner {v.Winner}; {v.Note} | "
            + string.Join(", ", v.Top.Select(k => $"{k.Name} {k.Downed}/{k.Killed}"))
            + (v.Gauntlet is { } g ? $" | gauntlet round {Math.Min(g.Round + 1, g.Queue.Count)} of {g.Queue.Count}, won {g.Won}, lost {g.Lost}, skipped {g.Skipped}, next {g.Next?.Name}{(v.IsRound ? ", this is a round" : "")}" : "") : "see 'help pickafight'";
    }

    IReadOnlyList<Choice>? List(string kind) => kind switch { "raid" => Raids, "boss" => Bosses, "unit" => Units, _ => null };

    Choice? Army(string kind, string number) =>
        List(kind) is { } from && int.TryParse(number, out int n) && n >= 0 && n < from.Count ? from[n] : null;
}
