using GutenStructure.WhatsNew;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace PickAFight;

public sealed class Mod : IMod, IModDataPhase
{
    /// <summary>The mod's manifest id. Saves and servers know it by this, so it never changes.</summary>
    public const string Id = "PickAFight";
    internal const string Name = Id;
    internal static Action<string> Log = _ => { };

    /// <summary>
    /// Our two armies and our own copies of the squads. A copy names no faction, so its people belong to our army from the moment they are made. The late
    /// pass, so squads that other mods make in code are there too.
    /// </summary>
    public void EditLateData(ModDataContext c)
    {
        Army(c, Catalog.ArmyA, "Raiders");
        Army(c, Catalog.ArmyB, "Challengers");
        int squads = 0, units = 0;
        var armies = Catalog.Raids(c.Data).Concat(Catalog.Bosses(c.Data)).ToList();
        foreach (string copy in armies.SelectMany(r => r.Squads).Select(s => s.Template).Distinct().Order(StringComparer.Ordinal))
        {
            var from = c.Data.Find(copy[Catalog.CopyOf("").Length..])!;
            var to = c.Add(copy, FcsRecordType.SquadTemplate, from.Name);
            // No uniques: there is one of each in the world, and we would take it.
            Copy(from, to, list => list is "leader" or "squad" or "squad2" or "choosefrom list" or "animals" or "animals2", r => c.Data.Find(r.TargetStringId)?.GetBool("unique") != true);
            Ours(to);
            squads++;
        }
        foreach (var u in Catalog.Units(c.Data))
        {
            var to = c.Add(u.Squads[0].Template, FcsRecordType.SquadTemplate, u.Name);
            bool animal = c.Data.Find(u.Id)!.Type == FcsRecordType.AnimalCharacter;
            to.References[animal ? "animals" : "squad"] = [new FcsReference(u.Id, Catalog.UnitSquad, 0, animal ? 100 : 0)];
            to.Ints["force speed"] = 3; to.Ints["crossbow levels"] = 1; to.Ints["robotics levels"] = 1; to.Bools["public day"] = true;
            Ours(to);
            units++;
        }
        int leaders = 0;
        foreach (string id in armies.SelectMany(r => r.Leaders).Distinct().Order(StringComparer.Ordinal)) { Leader(c, c.Data.Find(id)!); leaders++; }
        Starts(c);
        c.Log($"data: {squads} squads, {units} kinds of fighter, {leaders} leaders");
    }

    public const string Double = " (double)";

    /// <summary>A double of a named leader, for the battlefield. It is nobody's unique and has no bounty, so it can fall in every fight and come back.</summary>
    static void Leader(ModDataContext c, GameRecord from)
    {
        bool animal = from.Type == FcsRecordType.AnimalCharacter;
        string who = Catalog.LeaderOf(from.StringId) + "-self";
        // Its own name in the data: other mods go by that, and a double must not count as the real one's death (The Wasteland Remembers' titles).
        Person(c, who, from, from.Name + Double);
        var squad = c.Add(Catalog.LeaderOf(from.StringId), FcsRecordType.SquadTemplate, from.Name);
        squad.References[animal ? "animals" : "leader"] = [new FcsReference(who, 1, 0, animal ? 100 : 0)];
        squad.Ints["force speed"] = 3; squad.Ints["crossbow levels"] = 1; squad.Ints["robotics levels"] = 1; squad.Bools["public day"] = true;
        Ours(squad);
    }

    static FcsRecord Person(ModDataContext c, string id, GameRecord from, string name)
    {
        var to = c.Add(id, from.Type, name);
        Copy(from, to, list => list is not ("dialogue package" or "bounty factions" or "faction" or "unique replacement spawn" or "announcement dialogue" or "AI Goals"));
        to.Bools["unique"] = false; to.Ints["bounty amount"] = 0; to.Ints["bounty chance"] = 0; to.Ints["bounty amount fuzz"] = 0;
        return to;
    }

    const string Wanderer = "1533662-rebirth.mod", Guardian = "11623-Dialogue (10).mod", Foodcube = "43959-rebirth.mod";

    /// <summary>The battlefield's two game starts, far from every town and apart from the player's real saves.</summary>
    static void Starts(ModDataContext c)
    {
        Start(Catalog.StartWatch, "Battlefield: Watch", Wanderer, "Spectator", 1, "Easy",
            "You are alone at Skinner's Crawl with something to eat. Press FIGHT or Ctrl+F, pick two armies and watch them.");
        Start(Catalog.StartFight, "Battlefield: Join In", Guardian, "Veteran", 10, "Medium",
            "Ten veterans at Skinner's Crawl, armed and fed. Press FIGHT or Ctrl+F, then fight beside an army or take one on alone.");

        void Start(string id, string name, string person, string title, int people, string difficulty, string text)
        {
            if (c.Data.Find(person) is not { Type: FcsRecordType.Character } from) { c.Log($"no start '{name}': the game has no {person}"); return; }
            string who = Catalog.Prefix + title.ToLowerInvariant();
            var p = Person(c, who, from, title);
            var bag = p.References.TryGetValue("inventory", out var had) ? had : [];
            if (c.Data.Find(Foodcube) is not null) bag.Add(new FcsReference(Foodcube, 3, 100, 0));
            p.References["inventory"] = bag;
            var s = c.Add(id, FcsRecordType.NewGameStartoff, name);
            s.Bools["force start pos"] = true; s.Ints["start pos X"] = Catalog.FieldX; s.Ints["start pos Z"] = Catalog.FieldZ; s.Ints["money"] = 1000;
            s.Strings["description"] = text; s.Strings["difficulty"] = difficulty; s.Strings["style"] = "Combat";
            s.References["squad"] = [new FcsReference(who, people, 0, 0)];
        }
    }

    public void EditData(ModDataContext c) { }

    static void Ours(FcsRecord t)
    {
        t.Bools["dont multiply"] = true; t.Bools["roaming military"] = true; t.Bools["regenerates"] = false; t.Bools["is trader"] = false;
        t.References["AI packages"] = [new FcsReference(Catalog.AssaultPackage, 0, 0, 0)];
    }

    static void Copy(GameRecord from, FcsRecord to, Func<string, bool> lists, Func<GameReference, bool>? keep = null)
    {
        foreach (var (k, v) in from.Strings) to.Strings[k] = v;
        foreach (var (k, v) in from.Filenames) to.Filenames[k] = v;
        foreach (var (k, v) in from.Vector3S) to.Vector3S[k] = v;
        foreach (var (k, v) in from.Vector4S) to.Vector4S[k] = v;
        foreach (var (k, v) in from.Bools) to.Bools[k] = v;
        foreach (var (k, v) in from.Ints) to.Ints[k] = v;
        foreach (var (k, v) in from.Floats) to.Floats[k] = v;
        foreach (string l in from.ReferenceLists.Where(lists))
            to.References[l] = [.. from.GetReferences(l).Where(r => keep is null || keep(r)).Select(r => new FcsReference(r.TargetStringId, r.Values.Value0, r.Values.Value1, r.Values.Value2))];
    }

    /// <summary>"not real": no relation ever changes for it. Type 8 is a bandit, who breaks a gate that is only shut. They never run.</summary>
    static void Army(ModDataContext c, string id, string name)
    {
        var f = c.Add(id, FcsRecordType.Faction, name);
        f.Bools["not real"] = true; f.Bools["offers bounties"] = false; f.Bools["heals strangers"] = false; f.Bools["anti slavery"] = false;
        f.Ints["fundamental type"] = 8; f.Ints["default relation"] = -100; f.Ints["enemy classification"] = -10; f.Ints["business relations"] = -5;
        f.Ints["roaming population"] = 0; f.Ints["num ranks"] = 1; f.Ints["num negative ranks"] = 1; f.Ints["max prosperity"] = 1000;
        f.Floats["run away ratio of squad size"] = 0; f.Floats["run away ratio relative to enemy"] = 0; f.Floats["trustworthy"] = -100;
        f.Floats["road preference"] = 0; f.Floats["emotion fade rate"] = 1; f.Floats["building cost mult"] = 2; f.Floats["faces weirdness"] = .5f;
    }

    public void Initialize(ModContext c)
    {
        Log = c.Log;
        var raids = Catalog.Raids(c.Data); var units = Catalog.Units(c.Data); var bosses = Catalog.Bosses(c.Data);
        var danger = new Danger(c.Data);
        var desk = new Desk(raids, units, bosses, danger);
        var settings = new Settings();
        var group = c.AddSettings(settings);
        (desk.Send, desk.Tick) = (c.Enqueue, () => c.Tick);
        c.RegisterCommand("press", new PressCodec(desk), (world, _) => Press.Allowed(world, settings));
        c.RegisterSnapshotExtra("fight", new ViewCodec(desk));
        c.AddSystem("fights", ctx => new FightSystem(ctx.Find<PopulationSystem>()!, ctx.Data, ctx.Find<CombatSystem>()!, ctx.Find<LockSystem>()!, desk, settings), SystemAnchor.End);
        var panel = Panel.Add(c, desk, danger);
        // Not WhatsNewWindow.Add: that titles the window with the name of our .mod file, PickAFight.
        var seen = group.Settings.First(s => s.Key == WhatsNewWindow.SeenKey);
        var kept = group.Settings.First(s => s.Key == nameof(Settings.SavedFights));
        (panel.Kept, panel.Keep) = (SavedFights.Read(kept.Text), all => kept.Set(SavedFights.Write(all)));
        c.AddUi(panel.News = new WhatsNewWindow(c.Id, "Pick a Fight", c.Manifest.Version!.Value, () => seen.Text, seen.Set, () => panel.Playing, () => desk.PlayedBefore, WhatsNewChanges.All));
        c.AddConsoleCommand("pickafight", "pickafight raid|boss|unit <number> <people, 0 = its own> base|squad <north|east|south|west> | versus raid|boss|unit <number> <people> raid|boss|unit <number> <people> watch|join <side> | gauntlet base|squad <side> [raids|bosses] | gauntlet next|skip|stop | clean | rematch | status | list [text]",
            "Pick a Fight: starts, ends and shows fights", a => desk.Typed(a));
        c.Log($"{raids.Count} raids, {bosses.Count} bosses, {units.Count} kinds of fighter");
    }
}
