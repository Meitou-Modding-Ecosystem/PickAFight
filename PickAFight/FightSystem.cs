using System.Numerics;
using System.Text.Json;
using Meitou.Modding;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;

namespace PickAFight;

/// <summary>Brings the army, keeps it on its targets, counts, and takes it away again. One fight at a time.</summary>
public sealed class FightSystem(PopulationSystem population, PopulationData data, CombatSystem combat, LockSystem locks, Desk desk, Settings settings)
    : ISnapshotSource, ITickSystem, IModSaveData, IWorldReady, ICombatHitObserver, IKnockoutObserver, ICharacterDeathObserver, IChooserOwner, IGoalDesireFilter
{
    /// <summary>All that a save has to hold. Platoons carry the fight's number as their tag, their gear too.</summary>
    sealed class State
    {
        public int Number { get; set; }
        public string Phase { get; set; } = "";
        public string Army { get; set; } = "";
        public string Army2 { get; set; } = "";
        public int People2 { get; set; }
        /// <summary>Your squad is a side of it: always, but for an army against army that you only watch.</summary>
        public bool WithYou { get; set; } = true;
        public string NameA { get; set; } = "Them";
        public string NameB { get; set; } = "You";
        public int People { get; set; }
        public bool Battlefield { get; set; }
        public Gauntlet? Run { get; set; }
        /// <summary>On a clans server: the faction whose fight it is, by its id, and every clan's own gauntlet.</summary>
        public string Clan { get; set; } = "";
        public Dictionary<string, Gauntlet> Runs { get; set; } = [];
        /// <summary>This fight is a round of the gauntlet.</summary>
        public bool IsRound { get; set; }
        public bool AtBase { get; set; }
        public int Side { get; set; }
        public string Title { get; set; } = "";
        public string Where { get; set; } = "";
        public string By { get; set; } = "";
        public float X { get; set; }
        public float Z { get; set; }
        public int Total { get; set; }
        public int Dead { get; set; }
        /// <summary>Who stood at the last look, for the moments after a load when the squads aren't back yet.</summary>
        public int Up { get; set; }
        public int OurUp { get; set; }
        public int OurTotal { get; set; }
        public int OurDead { get; set; }
        public string Winner { get; set; } = "";
        public string Note { get; set; } = "";
        public long Ticks { get; set; }
        public Dictionary<string, int[]> Killers { get; set; } = [];
    }

    const int Look = 15;
    /// <summary>Your people further off than this are not part of the fight.</summary>
    const float InReach = 4000;
    const int Refusals = 25, CutOff = 40;
    /// <summary>The last army had ground to stand on, but no way to you.</summary>
    bool _noWay;
    State _s = new();
    /// <summary>The game was begun with one of our starts. Then named leaders come along.</summary>
    bool _field;
    /// <summary>The gauntlet and its raids of whoever the fight belongs to.</summary>
    Gauntlet? _run;
    List<Choice?> _queue = [];
    /// <summary>On a clans server: whose fight it is, as a place in the world's faction list. Everywhere else -1, as all players are one side.</summary>
    int _clan = -1;
    readonly Dictionary<string, (Gauntlet Run, List<Choice?> Queue)> _runs = [];
    int _away, _over;
    Rules.Clans _where; int _most = Rules.MostFighters;
    bool _loaded;
    int _quietArmy, _quietOurs, _cleanTries, _gone, _calm;
    int _army = -1, _army2 = -1;
    readonly HashSet<CharacterId> _npcs2 = [];
    readonly HashSet<int> _tagged = [];
    readonly Dictionary<CharacterId, (CharacterId Target, long At)> _orders = [];
    readonly Dictionary<CharacterId, long> _marches = [], _tried = [];
    readonly Dictionary<CharacterId, (CharacterId By, long At)> _lastHit = [];
    readonly Dictionary<CharacterId, string> _names = [];
    readonly HashSet<CharacterId> _down = [];
    /// <summary>When someone last came round in this fight.</summary>
    readonly Dictionary<CharacterId, long> _woke = [];
    readonly HashSet<CharacterId> _members = [], _ours = [], _been = [];

    string Tag => _s.Number.ToString();
    bool On => _s.Phase is "Arriving" or "Fighting";

    public void Ready(World world, bool fromSave)
    {
        _army = data.FactionIndex(Catalog.ArmyA); _army2 = data.FactionIndex(Catalog.ArmyB);
        desk.PlayedBefore = fromSave ? _loaded : null;
        if (!fromSave) _field = world.Players.StartId is Catalog.StartWatch or Catalog.StartFight;
        if (Press.Clans(world)) _clan = world.Players.Factions.FirstOrDefault(f => f.Exists && IdOf(f.Index) == _s.Clan)?.Index ?? -1;
        if (_loaded && _s.Phase != "") { LeaveAlone(_s.Army2 != ""); if (Press.Clans(world)) Feel(world); Mod.Log($"fight {_s.Number} {_s.Title} came back from the save: {_s.Phase}, {Mine(world).Count} squads"); }
        Show(world);
    }

    public void Write(Stream stream) { _s.Battlefield = _field; _s.Run = _runs.TryGetValue("", out var shared) ? shared.Run : null; _s.Runs = _runs.Where(r => r.Key != "").ToDictionary(r => r.Key, r => r.Value.Run); JsonSerializer.Serialize(stream, _s); }
    public void Read(Stream stream) { _s = JsonSerializer.Deserialize<State>(stream) ?? new(); _field = _s.Battlefield; _loaded = true;
        _runs.Clear();
        if (_s.Run is { } shared) _runs[""] = (shared, Raids(shared));
        foreach (var (clan, run) in _s.Runs) _runs[clan] = (run, Raids(run));
        FindRun();
    }

    string IdOf(int faction) => data.Relations.FactionOf(faction)?.Id ?? "";

    /// <summary>Hands the mod to the clan of whoever pressed the button. False while another clan's fight is on, or when they have no clan yet.</summary>
    bool Turn(World world, Press by)
    {
        if (world.Players.SeatOf(by) is not { Faction: { Exists: true, Dissolved: false } } seat) return false;
        string id = IdOf(seat.Faction.Index);
        if (_s.Phase != "") return _s.Clan == id;
        if (_s.Clan != id) { _s.Clan = id; _s.Note = ""; }
        _clan = seat.Faction.Index; FindRun();
        return true;
    }

    /// <summary>A clans server has one fight at a time, so nobody may hold it up: neither a clan that left nor results that nobody closes.</summary>
    void Tidy(World world)
    {
        if (_s.Phase is "" or "Cleaning") { _away = _over = 0; return; }
        bool there = world.Players.Of(_clan) is { Dissolved: false } clan && world.Players.PresentSeatsOf(clan) > 0;
        _away = there ? 0 : _away + Look; _over = _s.Phase == "Over" ? _over + Look : 0;
        string? why = _where == Rules.Clans.Off ? "the server's owner turned fights off" : _away >= Rules.AwayTicks ? "its clan is away" : _over >= Rules.OverTicks ? "it has been over for a while" : null;
        if (why is null) { Feel(world); return; }
        Mod.Log($"fight {_s.Number} is cleaned up: {why}");
        // A round that nobody saw to its end counts for nothing.
        _s.IsRound = false; Clean(world); Show(world);
    }

    readonly Queue<Press> _asks = [];
    FightView _view = FightView.None;
    public object? Publish(World world) => _view;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (Press.Clans(world)) (_where, _most) = (settings.Where, Math.Clamp(settings.ClansMost, 1, Rules.MostFighters)); else (_where, _most) = (Rules.Clans.Everything, Rules.MostFighters);
        foreach (var c in commands) if (c is Press p) _asks.Enqueue(p);
    }

    public void SlowWorld(World world)
    {
        while (_asks.TryDequeue(out var p))
        {
            if (_where == Rules.Clans.Off || Press.Clans(world) && !Turn(world, p)) continue;
            if (p.Ask is { } a) Start(world, a, p);
            else if (p.Verb == Verb.Clean) { if (_s.Phase != "") Clean(world); }
            else if (p.Run is { } g)
            {
                if (Rules.Refusal(_where, g.AtBase, false) is { } no) { if (_s.Phase == "") Refuse(no); Show(world); continue; }
                SetRun(new Gauntlet { Queue = [.. desk.Order(_field, g.What).Select(c => c.Id)], AtBase = g.AtBase, Side = g.Side });
                Mod.Log($"gauntlet: {_run!.Queue.Count} rounds");
                Next(world, p);
            }
            else if (p.Verb == Verb.Next) { if (!On) Next(world, p); }
            else if (p.Verb == Verb.Skip) { if (_run is not null && !On) { _run.Skip(); _s.Note = ""; } }
            else if (p.Verb == Verb.Stop) { if (_run is not null) { if (_s.IsRound && _s.Phase != "") Clean(world); _s.IsRound = false; SetRun(null); } }
            else if (p.Verb == Verb.Rematch && desk.Find(_s.Army) is { } again && (_s.Army2 == "" || desk.Find(_s.Army2) is not null))
            {
                // The old army has to be gone first.
                var same = new Ask(again, _s.People, _s.AtBase, _s.Side) { Army2 = _s.Army2 == "" ? null : desk.Find(_s.Army2), People2 = _s.People2, Join = _s.WithYou, Round = _s.IsRound && _s.Phase != "Over" };
                if (Clean(world)) Start(world, same, p);
                else _s.Note = "The last army is still leaving. Press Rematch again.";
            }
            Show(world);
        }
        if (Press.Clans(world) && world.Tick % Look == 0) Tidy(world);
        if (On) { _s.Ticks++; if (world.Tick % Look == 0) Timed(() => { Follow(world); Show(world); }); }
        else if (_s.Phase == "Over" && _s.Army2 != "" && world.Tick % Look == 0) { Stay(world); if (world.Tick % 60 == 0) Show(world); }
        else if (_s.Phase == "Cleaning" && world.Tick % Look == 0) { Clean(world); Show(world); }
        else if (world.Tick % 60 == 0) Show(world);
    }

    double _spent, _worst; int _looks;

    /// <summary>What this mod's own work takes, for the log.</summary>
    void Timed(Action look)
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp(); look();
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        _spent += took; _looks++; _worst = Math.Max(_worst, took);
        if (!On) OwnWork();
    }

    void OwnWork()
    {
        if (_looks > 0) Mod.Log($"own work: {_spent / _looks:0.0} ms each half second, longest {_worst:0.0} ms, {_s.Total + _s.OurTotal} people");
        _spent = _worst = _looks = 0;
    }

    // ---- start

    void Start(World world, Ask ask, Press by)
    {
        if (_s.Phase is not "") { if (Mine(world).Count > 0) { _s.Note = "Clean up the last fight first."; return; } }
        if (Rules.Refusal(_where, ask.AtBase, ask.Army2 is not null) is { } no) { Refuse(no); return; }
        var ours = Ours(world);
        if (ours.Count == 0) { Refuse((world.Players.Of(_clan)?.InCreation ?? world.Player.InCreation) ? "Finish making your characters first." : "Nobody in your squad is alive."); return; }

        // The one who asked, or their nearest to where they look: in a co-op game each player's squad may be somewhere else.
        var look = new Vector2(by.X, by.Z);
        var lead = Place(world, ours.Contains(by.Lead) ? by.Lead : ours.MinBy(o => Vector2.DistanceSquared(Place(world, o), look)));
        Vector2 at; string where; float reach = 0;
        if (ask.AtBase)
        {
            if (Base(world, lead) is not { } town) { Refuse("You don't have a base to raid yet."); return; }
            at = new(town.Position.X, town.Position.Z); where = town.Name;
            reach = Reach(world, town, at, ask.Side);
        }
        else { at = lead; where = "your squad"; }
        // Your own base may stand near a town: that is where you built it.
        if (!ask.AtBase && NearTown(at) is { } near) { Refuse($"Too close to {near}. Its people would get hurt."); return; }
        if (!ask.AtBase && NearBase(world, at) is { } theirs) { Refuse($"Too close to {theirs}, which belongs to another clan."); return; }
        ours.RemoveAll(o => Vector2.Distance(Place(world, o), at) > InReach + reach);
        if (ours.Count == 0) { Refuse($"Nobody of yours is near {where}."); return; }

        var (dx, dz) = Rules.Side(ask.Side);
        bool two = ask.Army2 is not null, withYou = !two || ask.Join;
        // To watch, you stand beside the field and not in it.
        if (!withYou) at += new Vector2(-dz, dx) * Aside;
        int people = Math.Clamp(ask.People > 0 ? ask.People : ask.Army.Size, 1, _most);
        int people2 = two ? Math.Clamp(ask.People2 > 0 ? ask.People2 : ask.Army2!.Size, 1, _most) : 0;
        string title = $"{ask.Army.Name} ({ask.Army.Faction})";
        _s = new State
        {
            Number = _s.Number + 1, Clan = _s.Clan, Phase = "Arriving", Army = ask.Army.Id, People = people, AtBase = ask.AtBase, Side = ask.Side, IsRound = ask.Round,
            Army2 = ask.Army2?.Id ?? "", People2 = people2, WithYou = withYou,
            Title = two ? $"{title} against {ask.Army2!.Name} ({ask.Army2.Faction})" : title,
            NameA = two ? ask.Army.Name : "Them", NameB = !two ? "You" : withYou ? $"{ask.Army2!.Name} and you" : ask.Army2!.Name,
            Where = where, X = at.X, Z = at.Y, By = Caller(world, by), OurTotal = withYou ? ours.Count : 0,
        };
        if (two && _s.NameA == _s.NameB) (_s.NameA, _s.NameB) = (_s.NameA + " 1", _s.NameB + " 2");
        Forget();
        Feel(world);
        LeaveAlone(two);

        // Two armies start nearer the middle, as they walk towards each other.
        int came = Bring(world, _army, ask.Army, people, at, new(dx, dz), two ? 500 : reach + 900);
        int came2 = two ? Bring(world, _army2, ask.Army2!, people2, at, new(-dx, -dz), 500) : 0;
        _s.Total = came; _s.OurTotal += came2;
        if (came == 0 || two && came2 == 0)
        {
            foreach (var p in Mine(world)) population.DespawnPlatoon(world, p.Id);
            Refuse(_noWay ? "There is no way to walk to you here. Try another side or another place." : two ? "No open ground for both armies. Try another side or another place." : "No open ground on that side. Try another one.");
            return;
        }
        if (came < people || came2 < people2) _s.Note = $"Only {came + came2} of {people + people2} found room.";
        Mod.Log($"fight {_s.Number}: {_s.Title}, {came} of {people} people from the {Rules.Sides[ask.Side].ToLowerInvariant()}{(two ? $", {came2} of {people2} opposite" : "")}, at {where}, {(withYou ? ours.Count : 0)} of ours");
    }

    /// <summary>The player who asked, once more than one has joined.</summary>
    static string Caller(World world, Press by) => world.Players.Seats.Count(s => s.PlayerId is not null) > 1 ? world.Players.SeatOf(by)?.Name ?? "" : "";

    const float Aside = 700;

    /// <summary>
    /// What the armies think of you. They are ours alone, so nothing of your game's changes. The other clans on a clans server are not in the fight, and
    /// a new one starts out as everybody's enemy, so there it is looked at again and again.
    /// </summary>
    void Feel(World world)
    {
        bool two = _s.Army2 != "", with = _s.WithYou;
        if (!Press.Clans(world)) { Set(data.Relations.PlayerFaction, true); return; }
        foreach (var f in world.Players.Factions) if (f.Exists) Set(f.Index, f.Index == _clan);

        void Set(int you, bool inIt)
        {
            foreach (var (army, how) in ((int, float)[])[(_army, inIt && with ? -100 : 0), (_army2, !inIt ? 0 : two && with ? 100 : two ? 0 : -100)])
                if (data.Relations.Get(army, you) != how) { data.Relations.Set(army, you, how); data.Relations.Set(you, army, how); }
        }
    }

    /// <summary>
    /// Keeps the armies off everybody who isn't in the fight. Two armies leave the whole world alone, and it leaves them alone. An army that came for
    /// you leaves the animals alone, but your friends can still help you against it.
    /// </summary>
    void LeaveAlone(bool two)
    {
        var r = data.Relations;
        for (int f = 0; f < r.Count; f++)
        {
            if (f == _army || f == _army2 || r.IsHuman(f)) continue;
            bool calm = two || r.Factions[f].Id is "3943-gamedata.base" or "40544-rebirth.mod";  // Wildlife, Herbivore
            foreach (int army in (int[])[_army, _army2]) { r.Set(army, f, calm ? 0 : -100); r.Set(f, army, calm ? 0 : -100); }
        }
    }

    /// <summary>Puts one army on the ground, squad by squad, and says how many found room.</summary>
    int Bring(World world, int faction, Choice army, int people, Vector2 at, Vector2 way, float off)
    {
        var weights = army.Squads.Select(s => s.Weight).ToArray(); var sent = new int[weights.Length];
        float room = MathF.Sqrt(people) * 25; int came = 0, refused = 0, cutOff = 0;
        // Walls keep an army out of a base, so only out in the open does it need a way to you.
        Vector3? goal = _s.AtBase ? null : new Vector3(at.X, world.Walkability.GroundHeight(at.X, at.Y), at.Y);
        // A squad drifts to its home whenever it has nothing to do, so that is the place nearest the fight.
        int home = data.Sites.MinBy(s => Vector2.DistanceSquared(at, new Vector2(s.Position.X, s.Position.Z)))?.Index ?? 0;
        // The leaders first, and never more of them than people asked for.
        var leaders = _field || army.Kind == Kind.Boss ? army.Leaders.Take(people).Select(Catalog.LeaderOf).ToList() : [];
        for (int squads = 0; came < people && squads < 3 * people + 60; squads++)
        {
            string? leader = squads < leaders.Count ? leaders[squads] : weights.Length == 0 && leaders.Count > 0 ? leaders[squads % leaders.Count] : null;
            int k = leader is null ? Rules.NextSquad(weights, sent) : -1, id = -1;
            // A refused spot is refused again, so each try looks wider.
            for (int t = 0; t < 8 && id < 0; t++)
            {
                id = population.SpawnPlatoon(world, faction, leader ?? army.Squads[k].Template, home, at + way * (off + room + t * 250), 0, room + 100 + t * 150, 0, people - came);
                // A squad can roll nobody, and some do most of the time. The roll hangs on the next squad's number, which a refusal doesn't use up,
                // so it is used up here: the same squad would roll nobody forever.
                if (id < 0) world.Platoons.NextId();
                // A ledge in the hills is ground to stand on, but nobody gets off it. After many of those, no more come.
                else if (goal is { } to && !Walks(world, id, to)) { population.DespawnPlatoon(world, id); id = -1; if (++cutOff >= CutOff) break; }
            }
            // A long row of refusals means there is no room.
            if (id < 0) { if (cutOff >= CutOff || ++refused >= Refusals) break; if (leader is null) sent[k]++; continue; }
            refused = 0;
            var p = world.Platoons.Find(id)!;
            p.ModTags[Mod.Name] = Tag; came += p.Size;
            if (leader is null) sent[k]++;
        }
        _noWay = came == 0 && cutOff > 0;
        Mod.Log($"{army.Name}: {came} of {people} people in {sent.Sum() + leaders.Count} squads{(refused >= Refusals ? ", no more room" : "")}{(cutOff > 0 ? $", {cutOff} spots with no way to you" : "")}");
        return came;
    }

    static bool Walks(World world, int id, Vector3 to)
    {
        var at = world.Platoons.Find(id)!.Position;
        return !world.Walkability.FindPath(new Vector3(at.X, world.Walkability.GroundHeight(at.X, at.Y), at.Y), to).Unreachable;
    }

    void SetRun(Gauntlet? run)
    {
        if (run is null) _runs.Remove(_s.Clan); else _runs[_s.Clan] = (run, Raids(run));
        FindRun();
    }

    void FindRun() => (_run, _queue) = _runs.TryGetValue(_s.Clan, out var had) ? had : (null, []);
    List<Choice?> Raids(Gauntlet run) => [.. run.Queue.Select(id => desk.Find(id))];
    static GauntletView View(Gauntlet run, List<Choice?> queue) => new(queue, run.Round, run.Won, run.Lost, run.Skipped, run.AtBase, run.Side, run.Seconds);

    /// <summary>Sends the gauntlet's next raid, or the same one again after a loss.</summary>
    void Next(World world, Press by)
    {
        if (_run is null) return;
        // A raid of a mod that is gone can't come.
        while (!_run.Done && _queue[_run.Round] is null) _run.Skip();
        if (_run.Done) return;
        if (!Clean(world)) { _s.Note = "The last army is still leaving. Try again in a moment."; return; }
        // The army that beat you is gone by now, so your people get the time to come round.
        if (!Ours(world).Any(o => Fit(world, o, out _))) { Refuse(Ours(world).Count == 0 ? "Nobody in your squad is alive." : "Nobody of yours is standing. Start the round when someone is."); return; }
        Start(world, new Ask(_queue[_run.Round]!, 0, _run.AtBase, _run.Side) { Round = true }, by);
    }

    void Refuse(string why) { _s = new State { Number = _s.Number, Clan = _s.Clan, Note = why }; Mod.Log("no fight: " + why); }

    void Forget() { Wasteland.Forget(); _still = null; _quietArmy = _quietOurs = _cleanTries = _gone = _calm = 0; _been.Clear(); _tagged.Clear(); _orders.Clear(); _marches.Clear(); _tried.Clear(); _lastHit.Clear(); _names.Clear(); _down.Clear(); _woke.Clear(); }

    /// <summary>The player's outpost nearest a point.</summary>
    PlayerTown? Base(World world, Vector2 near) => Base(world, near, _clan);
    static PlayerTown? Base(World world, Vector2 near, int clan) =>
        world.Buildings.Towns.Where(t => (clan < 0 || t.Owner == clan) && world.Buildings.All.Any(b => b.Town == t.Number && b.Complete))
            .MinBy(t => Vector2.DistanceSquared(near, new Vector2(t.Position.X, t.Position.Z)));

    /// <summary>How far the base stretches to a side, walls included.</summary>
    static float Reach(World world, PlayerTown town, Vector2 at, int side)
    {
        var (dx, dz) = Rules.Side(side);
        return world.Buildings.All.Where(b => b.Town == town.Number).Select(b => (b.Position.X - at.X) * dx + (b.Position.Z - at.Y) * dz).DefaultIfEmpty(0).Max(d => Math.Max(d, 0));
    }

    /// <summary>A living town whose people would be in the way.</summary>
    string? NearTown(Vector2 at)
    {
        foreach (var site in data.Sites)
            if (site.Town.Faction is not null && Vector2.DistanceSquared(at, new Vector2(site.Position.X, site.Position.Z)) < 3000f * 3000f) return site.Record.Name;
        return null;
    }

    /// <summary>On a clans server, a base of somebody else that a fight out here would spill over.</summary>
    string? NearBase(World world, Vector2 at) => _clan < 0 ? null :
        world.Buildings.Towns.Where(t => t.Owner != _clan && !t.Twin && Vector2.DistanceSquared(at, new Vector2(t.Position.X, t.Position.Z)) < 3000f * 3000f)
            .FirstOrDefault(t => world.Buildings.All.Any(b => b.Town == t.Number && b.Complete))?.Name;

    // ---- the fight

    List<Platoon> Mine(World world) => [.. world.Platoons.All.Where(p => p.ModTags.TryGetValue(Mod.Name, out _))];

    /// <summary>The living people of whoever the fight belongs to.</summary>
    List<CharacterId> Ours(World world)
    {
        var t = world.Characters; var l = new List<CharacterId>();
        for (int i = 0; i < t.Next.Length; i++)
            if (t.Next[i].Alive && t.Cold(i) is { IsPlayer: true, Medical.Dead: false } c && (_clan < 0 || c.Faction == _clan && !c.Departed)) l.Add(t.IdOf(i));
        return l;
    }

    static Vector2 Place(World world, CharacterId id) => world.Characters.TryResolveNext(id, out int s) ? new(world.Characters.Next[s].Position.X, world.Characters.Next[s].Position.Z) : default;
    static bool Fit(World world, CharacterId id, out int slot) =>
        world.Characters.TryResolveNext(id, out slot) && world.Characters.Cold(slot) is { IsImprisoned: false, Medical: { Dead: false, Incapacitated: false } };

    void Gather(World world)
    {
        _members.Clear(); _ours.Clear(); _npcs2.Clear();
        foreach (var p in Mine(world))
        {
            if (p.SquadId < 0 || world.Squads.Find(p.SquadId) is not { } squad) continue;
            (p.Faction == _army2 ? _npcs2 : _members).UnionWith(squad.Members);
            if (!_tagged.Add(p.Id)) continue;
            // So that clean up knows their gear from yours.
            foreach (var m in squad.Members)
            {
                if (!world.Characters.TryResolveNext(m, out int s) || world.Characters.Cold(s) is not { } c) continue;
                // On the field a double goes by the leader's own name.
                if (c.Name.EndsWith(Mod.Double, StringComparison.Ordinal)) c.Name = c.Name[..^Mod.Double.Length];
                if (c.Animal is null && c.Faction >= 0) Wasteland.LeaveAlone(c.Name, data.Relations.Factions[c.Faction].Name);
                if (c.Inventory is { } bag) foreach (var item in bag.All()) item.SetTag(Mod.Name, Tag);
            }
        }
        // A cut-off limb is a new thing, so it is marked where it lies.
        foreach (var g in world.GroundItems.All)
            if (g.Fall is { } fall && (_members.Contains(fall.Character) || _npcs2.Contains(fall.Character)) && g.Item.TagOf(Mod.Name).Length == 0) g.Item.SetTag(Mod.Name, Tag);
        var at = new Vector2(_s.X, _s.Z);
        _ours.UnionWith(_npcs2);
        if (_s.WithYou) _ours.UnionWith(Ours(world).Where(o => Vector2.Distance(Place(world, o), at) < InReach * 1.5f));
        _been.UnionWith(_ours);
    }

    void Follow(World world)
    {
        Gather(world);
        var platoons = Mine(world);
        if (_s.Phase == "Arriving" && platoons.Count > 0 && platoons.All(p => p.SquadId >= 0)) { _s.Phase = "Fighting"; Mod.Log($"fight {_s.Number}: all {_members.Count + _npcs2.Count} are here"); }

        var armyA = Standing(world, _members); var sideB = Standing(world, _ours);

        // A squad that has not come yet still stands.
        _quietArmy = Quiet(_quietArmy, armyA, platoons.Any(p => p.SquadId < 0 && p.Faction != _army2));
        _quietOurs = Quiet(_quietOurs, sideB, platoons.Any(p => p.SquadId < 0 && p.Faction == _army2));
        int Quiet(int soFar, List<Fighter> up, bool coming) => Rules.Quiet(soFar, Look, coming || up.Count > 0, coming || up.Any(f => world.Tick - _woke.GetValueOrDefault(f.Id, -9999) >= Rules.SteadyTicks));
        if (Rules.Judge(_quietArmy, _quietOurs) is not Rules.Verdict.None and var v)
        {
            Show(world);
            // Nobody of yours stands there, and nobody lies there either: you walked away from it.
            bool left = v == Rules.Verdict.A && _s.Army2 == "" && _s.OurUp > 0 && !_ours.Any(o => world.Characters.TryResolveNext(o, out _));
            if (left) End(Rules.Verdict.Draw, "You got away"); else End(v);
            return;
        }

        // An army out of reach is taken off the land by the game, for as long as nobody is near. Then nobody is left to fight.
        bool Lost(List<Fighter> up, bool second) => up.Count == 0 && platoons.Any(p => p.SquadId < 0 && p.Faction == _army2 == second);
        _gone = Lost(armyA, false) || _s.Army2 != "" && Lost(sideB, true) ? _gone + Look : 0;
        // The game only brings in who is near a camera or right beside your people, and you may be looking somewhere else.
        if (_gone >= Rules.GoneTicks && _s.Phase == "Arriving" && (_members.Count == 0 || _s.Army2 != "" && _npcs2.Count == 0))
        {
            Show(world); End(Rules.Verdict.Draw, "They never got here", counts: false);
            _s.Note = $"People only arrive where you are looking. Look at {_s.Where}, then try again.";
            return;
        }
        if (_gone >= Rules.GoneTicks) { Show(world); End(Rules.Verdict.Draw, _s.Army2 == "" ? "They lost your trail" : "They never met"); return; }

        // Nobody gets at anybody, such as over a cliff. A siege can take its time.
        _calm = _s.AtBase ? 0 : _calm + Look;
        if (_calm >= Rules.CalmTicks)
        {
            Show(world);
            End(Rules.Ahead(_s.Up, _s.Total, _s.OurUp, _s.OurTotal), _s.Army2 == "" ? "They lost your trail" : "They never met");
            return;
        }

        // Your own people do as you tell them.
        Drive(world, armyA, sideB);
        if (_npcs2.Count > 0) Drive(world, [.. sideB.Where(f => _npcs2.Contains(f.Id))], armyA);
    }

    sealed record Fighter(CharacterId Id, Vector3 At, int Slot) { public int Mob { get; set; } }

    static List<Fighter> Standing(World world, IEnumerable<CharacterId> who)
    {
        var up = new List<Fighter>();
        foreach (var m in who) if (Fit(world, m, out int s)) up.Add(new(m, world.Characters.Next[s].Position, s));
        return up;
    }

    /// <summary>Sends each of an army at someone of the other side.</summary>
    void Drive(World world, List<Fighter> fit, List<Fighter> foes)
    {
        if (fit.Count == 0 || foes.Count == 0) return;
        var foe = foes.ToDictionary(f => f.Id);
        foreach (var f in fit) if (_orders.TryGetValue(f.Id, out var had) && foe.TryGetValue(had.Target, out var at0)) at0.Mob++;
        var groups = new Dictionary<CharacterId, List<CharacterId>>();
        var walks = new Dictionary<CharacterId, Vector3>();
        var shut = new HashSet<int>(); var busyAtGate = new Dictionary<int, int>(); var seen = new HashSet<int>();
        var meet = Meeting(world);
        foreach (var (id, at, slot) in fit)
        {
            int squad = world.Characters.Cold(slot)!.SquadId;
            bool fighting = world.Characters.Next[slot].Task == (byte)CharacterTask.Attack;
            // One look for the whole squad: is there a wall or a shut gate between it and you?
            if (seen.Add(squad) && !locks.NotBlocked(world, at, foes.MinBy(f => Vector3.DistanceSquared(at, f.At))!.At)) shut.Add(squad);
            if (shut.Contains(squad) && fighting) busyAtGate[squad] = busyAtGate.GetValueOrDefault(squad) + 1;
        }
        foreach (var (id, at, slot) in fit)
        {
            int squad = world.Characters.Cold(slot)!.SquadId;
            bool fighting = combat.StateOf(id) is { Engaged: true } || world.Characters.Next[slot].Task == (byte)CharacterTask.Attack;
            if (shut.Contains(squad))
            {
                if (fighting) continue;
                // The game lets some eight of a squad work on a gate, and the others give up and stroll off. So they run to the gate together,
                // eight try it, and the rest wait there until there is a way in.
                var spot = Spread(meet, id);
                bool there = Vector2.Distance(new(at.X, at.Z), new(spot.X, spot.Z)) < 200;
                if (there && busyAtGate.GetValueOrDefault(squad) < AtTheGate && world.Tick - _tried.GetValueOrDefault(id, -9999) > 660)
                {
                    _tried[id] = world.Tick; busyAtGate[squad] = busyAtGate.GetValueOrDefault(squad) + 1;
                }
                else
                {
                    if (!there) March(id, slot, spot);
                    _orders.Remove(id);
                    continue;
                }
            }
            else if (!fighting)
            {
                // Nobody chases someone that far off: they march up first, and attack from close by.
                var near = foes.MinBy(f => Vector3.DistanceSquared(at, f.At))!.At;
                var way = at - near; way.Y = 0;
                if (way.Length() > CloseBy)
                {
                    if (_orders.Remove(id, out var gone) && foe.TryGetValue(gone.Target, out var let)) let.Mob--;
                    March(id, slot, Spread(near + Vector3.Normalize(way) * CloseBy * .5f, id));
                    continue;
                }
            }
            if (_orders.TryGetValue(id, out var o))
            {
                bool good = foe.TryGetValue(o.Target, out var old);
                // Someone who stopped, to patch up a friend say, is sent on.
                if (good && (fighting || world.Tick - o.At < 90)) continue;
                if (good) old!.Mob--;
                _orders.Remove(id);
            }
            var best = foes.MinBy(f => Rules.TargetScore(Vector3.DistanceSquared(at, f.At), f.Mob))!;
            best.Mob++;
            _orders[id] = (best.Id, world.Tick);
            if (!groups.TryGetValue(best.Id, out var g)) groups[best.Id] = g = [];
            g.Add(id);
        }
        foreach (var (target, who) in groups) world.Defer(new AttackOrder(who, target) { Tick = world.Tick + 1, Source = TaskSource.Order, Cause = "Pick a Fight" });
        if (walks.Count > 0) world.Defer(new MoveOrder([.. walks.Keys], meet) { Tick = world.Tick + 1, Points = walks });

        void March(CharacterId id, int slot, Vector3 to)
        {
            long since = world.Tick - _marches.GetValueOrDefault(id, -9999);
            if (since <= 45 || since <= 300 && world.Characters.Next[slot].Task == (byte)CharacterTask.GoTo) return;
            walks[id] = to; _marches[id] = world.Tick;
        }
    }

    /// <summary>Who stays on the field after a fight. Read by every thread, so it is only ever swapped for a new one.</summary>
    volatile HashSet<CharacterId>? _still;

    public void Register(ChooserRegistry chooser) => chooser.DesireFilter(this);

    /// <summary>Those who stay on the field still fight back and patch each other up, but want nothing else, such as to go and ransack a town.</summary>
    public float Desire(World world, in GoalDesireAsk ask) =>
        ask.Kind is not (GoalDesireKind.Goal or GoalDesireKind.HeldScore) || _still is not { } still || !still.Contains(ask.Character)
        || ask.Type is TaskType.Idle or TaskType.AttackEnemies or TaskType.ProtectAllies or TaskType.ProtectOwnSquad or TaskType.SelfPreservation
            or TaskType.NotBeUnarmed or TaskType.GetReEquipped or TaskType.JobMedic or TaskType.JobRepairRobot or TaskType.FirstAidOrder or TaskType.FirstAidRobot
            ? ask.Desire : 0;

    /// <summary>The army that won gathers on the field till the clean-up. Left alone, its squads walk off to the nearest town.</summary>
    void Stay(World world)
    {
        Gather(world);
        _still = [.. _members, .. _npcs2];
        var field = new Vector3(_s.X, 0, _s.Z); var walks = new Dictionary<CharacterId, Vector3>();
        foreach (var (id, at, slot) in Standing(world, _members.Concat(_npcs2)))
        {
            var spot = Spread(field, id);
            // Some come round angry and go for whoever is near, though they have nothing against you.
            bool fighting = world.Characters.Next[slot].Task == (byte)CharacterTask.Attack;
            var state = combat.StateOf(id);
            bool yours = fighting && world.Characters.TryResolveNext(new CharacterId(state.TargetSlot, state.TargetGeneration), out int foe) && world.Characters.Cold(foe) is { IsPlayer: true } who
                && (!_s.WithYou || _clan >= 0 && who.Faction != _clan);
            if (!yours && (fighting || Vector2.Distance(new(at.X, at.Z), new(spot.X, spot.Z)) < 150)) continue;
            if (world.Tick - _marches.GetValueOrDefault(id, -9999) <= 90) continue;
            walks[id] = spot; _marches[id] = world.Tick;
        }
        if (walks.Count > 0) world.Defer(new MoveOrder([.. walks.Keys], field) { Tick = world.Tick + 1, Points = walks });
    }

    const int AtTheGate = 8;
    const float CloseBy = 600;

    /// <summary>Where they gather when they are shut out: outside the gate on their side, or outside the wall when there is none.</summary>
    Vector3 Meeting(World world)
    {
        var at = new Vector3(_s.X, 0, _s.Z); var (dx, dz) = Rules.Side(_s.Side);
        Fixture? gate = null; float best = float.MinValue;
        foreach (var f in world.Fixtures.All)
        {
            if (f is not { Kind: FixtureKind.Door, IsGate: true }) continue;
            var to = new Vector2(f.Position.X - at.X, f.Position.Z - at.Z);
            if (to.Length() is not (> 1 and < 3000)) continue;
            // Next to another clan's base only your own gate counts.
            if (_clan >= 0 && world.Buildings.Towns.Where(t => !t.Twin).MinBy(t => Vector3.DistanceSquared(t.Position, f.Position)) is { } town && town.Owner != _clan) continue;
            float fits = Vector2.Dot(Vector2.Normalize(to), new Vector2(dx, dz));
            if (fits > best) (best, gate) = (fits, f);
        }
        var off = gate is null ? new Vector2(dx, dz) : new Vector2(gate.Position.X - at.X, gate.Position.Z - at.Z);
        float far = gate is null ? Outside(world) + 250 : off.Length() + 250;
        off = Vector2.Normalize(off) * far;
        return new Vector3(at.X + off.X, gate?.Position.Y ?? 0, at.Z + off.Y);
    }

    float Outside(World world) => Base(world, new(_s.X, _s.Z)) is { } town ? Reach(world, town, new(_s.X, _s.Z), _s.Side) : 0;

    /// <summary>A place of one's own in the crowd, always the same one.</summary>
    static Vector3 Spread(Vector3 at, CharacterId id)
    {
        float angle = id.Slot * 2.39996f, far = 12 * MathF.Sqrt(id.Slot % 100);
        return at + new Vector3(MathF.Cos(angle) * far, 0, MathF.Sin(angle) * far);
    }

    void End(Rules.Verdict v, string? why = null, bool counts = true)
    {
        _s.Phase = "Over";
        _s.Winner = v switch { Rules.Verdict.A => _s.Army2 == "" ? "The army wins" : _s.NameA + " wins", Rules.Verdict.B => _s.Army2 == "" ? "You win" : _s.NameB + (_s.WithYou ? " win" : " wins"), _ => why ?? "Nobody is left standing" };
        if (counts && _s.IsRound && _run is not null)
        {
            _run.Over(v == Rules.Verdict.B, _s.Ticks / 30.0);
            Mod.Log($"gauntlet: won {_run.Won}, lost {_run.Lost}, {(_run.Done ? "all done" : $"next is round {_run.Round + 1} of {_run.Queue.Count}")}");
        }
        Mod.Log($"fight {_s.Number} over after {_s.Ticks / 30} s: {_s.Winner}");
    }

    // ---- who did what

    bool InIt(CharacterId id) => _members.Contains(id) || _ours.Contains(id);

    string NameOf(World world, CharacterId id)
    {
        if (_names.TryGetValue(id, out var n)) return n;
        if (!world.Characters.TryResolveNext(id, out int s) || world.Characters.Cold(s) is not { } c) return "";
        // Many share a name, so they are told apart by a number. Someone with a name of their own gets one only when it is taken.
        bool own = c.IsPlayer || c.RecordId.StartsWith(Catalog.LeaderOf(""), StringComparison.Ordinal) || data.Db.Find(c.RecordId)?.GetBool("named") == true;
        string name = (c.IsPlayer ? "*" : "") + c.Name; n = own ? name : $"{name} 1";
        for (int i = 2; _names.ContainsValue(n); i++) n = $"{name} {i}";
        return _names[id] = n;
    }

    void Credit(World world, CharacterId by, int which)
    {
        if (by.IsNone || !InIt(by) || NameOf(world, by) is not { Length: > 0 } n) return;
        if (!_s.Killers.TryGetValue(n, out var k)) _s.Killers[n] = k = [0, 0, _ours.Contains(by) ? 1 : 0];
        k[which]++;
    }

    public void HitResolved(World world, in CombatHit hit)
    {
        if (On && InIt(hit.Victim)) _calm = 0;
        if (On && !hit.Attacker.IsNone) _lastHit[hit.Victim] = (hit.Attacker, world.Tick);
    }

    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        if (!On || !InIt(change.Character)) return;
        if (!change.Unconscious) { _down.Remove(change.Character); _woke[change.Character] = world.Tick; return; }
        if (_down.Add(change.Character) && _lastHit.TryGetValue(change.Character, out var h) && world.Tick - h.At < 300) Credit(world, h.By, 0);
    }

    public void Died(World world, in CharacterDeath death)
    {
        if (_s.Phase is not ("Arriving" or "Fighting" or "Over")) return;
        if (_ours.Contains(death.Victim)) _s.OurDead++;
        else if (_members.Contains(death.Victim)) _s.Dead++;
        else return;
        var by = death.Killer.IsNone && _lastHit.TryGetValue(death.Victim, out var h) ? h.By : death.Killer;
        Credit(world, by, 1);
    }

    // ---- away with it

    /// <summary>Takes the army, its bodies and its gear out of the world, looted or not. False while a squad can't go yet.</summary>
    bool Clean(World world)
    {
        OwnWork();
        if (_s.Phase == "") return true;
        if (_s.Phase != "Cleaning") { _cleanTries = 0; _s.Phase = "Cleaning"; }
        Gather(world);   // squads that only just came still need their gear marked
        int stolen = Loot.LeaveBehind(world, _members.Concat(_npcs2), Tag);
        if (stolen > 0) Mod.Log($"clean up: {stolen} things they took from others lie where they stood");
        var platoons = Mine(world); int left = 0;
        foreach (var p in platoons) if (!population.DespawnPlatoon(world, p.Id)) left++;
        // Once, when nobody of them is left to drop anything more.
        var (taken, lying) = left == 0 ? Loot.TakeBack(world, data, Tag) : (0, 0);
        if (taken + lying > 0 || platoons.Count > 0)
        {
            int others = world.GroundItems.All.Count(g => Vector2.Distance(new(g.Position.X, g.Position.Z), new(_s.X, _s.Z)) < 2000);
            Mod.Log($"clean up: {platoons.Count - left} squads, {lying} things on the ground and {taken} looted things gone, {left} squads still to go, {others} other things lie there");
        }
        if (left > 0 && ++_cleanTries < 60) { _s.Note = "Taking the last of them away..."; return false; }
        if (left > 0) { _s.Note = $"{left} squads can't be taken away right now. Try again in a moment."; _s.Phase = "Over"; return false; }

        _s = new State { Number = _s.Number, Clan = _s.Clan, Note = taken == 0 ? "Cleaned up." : $"Cleaned up, with {taken} looted {(taken == 1 ? "thing" : "things")}." }; Forget();
        return true;
    }

    void Show(World world)
    {
        int up = 0, ourUp = 0;
        int Coming(bool second) => Mine(world).Where(p => p.SquadId < 0 && p.Faction == _army2 == second).Sum(p => p.Size);
        if (_s.Phase is not "")
        {
            if (!On) Gather(world);
            up = _members.Count(m => Fit(world, m, out _)) + Coming(false);
            ourUp = _been.Count(m => Fit(world, m, out _)) + Coming(true); // Somebody who walked off still stands.
            // The result stays as it was when the fight ended, though people come round after it.
            if (_s.Phase == "Over") (up, ourUp) = (_s.Up, _s.OurUp);
            else (_s.Up, _s.OurUp) = (up, ourUp);
            ourUp = Math.Min(ourUp, _s.OurTotal - _s.OurDead);
        }
        bool clans = Press.Clans(world);
        PlayerTown? home = null;
        if (!clans) { var ours = Ours(world); home = ours.Count > 0 ? Base(world, Place(world, ours[0])) : null; }
        var top = _s.Killers.Select(k => new Killer(k.Key.TrimStart('*'), k.Key.StartsWith('*'), k.Value.Length > 2 && k.Value[2] == 1, k.Value[0], k.Value[1], _names.FirstOrDefault(n => n.Value == k.Key, new(CharacterId.None, "")).Key))
            .OrderByDescending(k => k.Downed + k.Killed).ThenByDescending(k => k.Killed).ThenBy(k => k.Name, StringComparer.Ordinal).Take(8).ToList();
        _view = new FightView(_s.Phase, _s.Title, _s.Where, _s.Total, Math.Min(up, _s.Total - _s.Dead), _s.Dead, _s.OurTotal, ourUp, _s.OurDead, _s.Winner, _s.Ticks / 30.0, _s.Note, top,
            desk.Find(_s.Army) is not null, home?.Name, _s.NameA, _s.NameB, _field,
            clans || _run is null ? null : View(_run, _queue), _s.IsRound && _run is not null)
        { Host = FightView.Here, A = desk.Find(_s.Army), B = _s.Army2 == "" ? null : desk.Find(_s.Army2), By = _s.By, Fresh = _field && _s.Number == 0 && !world.Player.InCreation && !clans, Closed = !Press.Allowed(world, settings),
            Clans = clans, OnlyBase = _where == Rules.Clans.OwnBase, Most = clans ? _most : 0, Clan = _clan, Sides = clans ? Sides(world) : [] };
    }

    /// <summary>What each clan with somebody there has of its own.</summary>
    List<Side> Sides(World world)
    {
        var there = world.Players.Factions.Where(f => f is { Exists: true, Dissolved: false } && world.Players.PresentSeatsOf(f) > 0).ToList();
        if (there.Count == 0) return [];
        var built = world.Buildings.All.Where(b => b.Complete).Select(b => b.Town).ToHashSet();
        var homes = world.Buildings.Towns.Where(t => built.Contains(t.Number)).GroupBy(t => t.Owner).ToDictionary(g => g.Key, g => g.ToList());
        var someone = new Dictionary<int, Vector3>(); var t = world.Characters;
        for (int i = 0; i < t.Next.Length; i++) if (t.Next[i].Alive && t.Cold(i) is { IsPlayer: true, Medical.Dead: false, Departed: false } c) someone.TryAdd(c.Faction, t.Next[i].Position);
        return [.. there.Select(f => new Side(f.Index,
            homes.TryGetValue(f.Index, out var own) && someone.TryGetValue(f.Index, out var at) ? own.MinBy(h => Vector3.DistanceSquared(at, h.Position))!.Name : null,
            _runs.TryGetValue(IdOf(f.Index), out var run) ? View(run.Run, run.Queue) : null))];
    }
}
