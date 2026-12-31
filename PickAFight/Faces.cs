using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;

namespace PickAFight;

/// <summary>One kind of person in an army, for the window.</summary>
public sealed record Member(string Id, string Name, int Count, bool Named);

/// <summary>Who is in an army and what they are like, read from the player's own game data.</summary>
sealed class Faces(GameDatabase db, Danger danger)
{
    readonly Dictionary<(string, int, bool), List<Member>> _crews = [];
    readonly Dictionary<string, float[]> _stats = [];

    /// <summary>A boss without his town.</summary>
    public string Who(Choice c) => c.Kind == Kind.Boss && db.Find(Lead(c, true)) is { } r ? r.Name : c.Name;
    public string Place(Choice c) => c.Kind == Kind.Boss && c.Name.Length > Who(c).Length + 4 ? c.Name[(Who(c).Length + 4)..] : "";

    /// <summary>The face of an army: the boss, else its leader when he comes, else its commonest fighter.</summary>
    public string Lead(Choice c, bool leaders) =>
        c.Kind == Kind.Unit ? c.Id
        : c.Kind == Kind.Boss ? c.Leaders.FirstOrDefault(l => db.Find(l) is { } r && c.Name.StartsWith(r.Name + " at ", StringComparison.Ordinal)) ?? c.Leaders.FirstOrDefault() ?? ""
        : leaders && c.Leaders.Count > 0 ? c.Leaders[0] : Crew(c, c.Size, false).FirstOrDefault()?.Id ?? "";

    public bool Beast(string id) => db.Find(id) is { Type: FcsRecordType.AnimalCharacter };
    public string Name(string id) => db.Find(id)?.Name ?? "";
    public int Bounty(Choice c) => db.Find(Lead(c, true))?.GetInt("bounty amount") ?? 0;

    public List<Member> Crew(Choice c, int people, bool leaders)
    {
        if (_crews.TryGetValue((c.Id, people, leaders), out var had)) return had;
        var named = c.Kind == Kind.Boss || leaders ? c.Leaders.Take(people).Select(l => new Member(l, Name(l), 1, true)).ToList() : [];
        // The boss first, however the game lists them.
        if (c.Kind == Kind.Boss) { string lead = Lead(c, true); named = [.. named.OrderByDescending(m => m.Id == lead)]; }
        int left = Math.Max(0, people - named.Count);
        var rest = danger.Makeup(c with { Size = Math.Max(1, left) }).GroupBy(m => m.Name).Select(g => new Member(g.First().Id, g.Key, (int)Math.Round(g.Sum(m => m.Share) * left), false))
            .Where(m => m.Count > 0).OrderByDescending(m => m.Count).ThenBy(m => m.Name, StringComparer.Ordinal);
        return _crews[(c.Id, people, leaders)] = [.. named, .. rest];
    }

    static readonly (string Name, StatsEnumerated Stat)[] Shown = [("Attack", StatsEnumerated.MeleeAttack), ("Defense", StatsEnumerated.MeleeDefence), ("Martial arts", StatsEnumerated.MartialArts),
        ("Strength", StatsEnumerated.Strength), ("Toughness", StatsEnumerated.Toughness), ("Dexterity", StatsEnumerated.Dexterity)];

    public IEnumerable<(string Name, float Value)> Tape(string id)
    {
        if (!_stats.TryGetValue(id, out var s)) _stats[id] = s = db.Find(id) is { } r ? danger.Stats(r) : [];
        return s.Length == 0 ? [] : Shown.Select(x => (x.Name, s[(int)x.Stat]));
    }
}
