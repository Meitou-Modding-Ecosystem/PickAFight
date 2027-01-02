using GutenStructure.WhatsNew;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace PickAFight;

/// <summary>
/// The window: the wanted board and the lists, the fight card, the gauntlet, a small scoreboard while they fight, and how it went. Each frame it is
/// laid out anew, and a click is answered by the button of that name in the next one.
/// </summary>
sealed class Panel(Desk desk, Faces faces, int[] armies) : Kit, IUiExtension
{
    const float Wide = 1180, High = 850, Pad = 24, Gap = 8, Line = 36, Low = 790;
    static readonly int[] Sizes = [0, 10, 25, 50, 100, 200, 400, 700, Rules.Huge, 1500, Rules.MostFighters];
    static readonly string[] Levels = ["", "Easy", "Fair", "Hard", "Brutal", "Deadly"];

    static volatile bool s_open;
    /// <summary>What is picked for one army.</summary>
    sealed class Pick { public Kind Kind = Kind.Boss; public int Faction, Size, First; public Choice? Army; }

    readonly Pick[] _picks = [new(), new()];
    int _editing, _mode = 1, _side = 1;   // mode 0: raid my base, 1: attack my squad, 2: army against army, 3: gauntlet, 4: saved fights
    bool _card, _wasOn, _baseSeen, _runSeen, _runAtBase, _more;
    int _look, _runRound = -1;
    Rounds _what;
    Vector2 _moved, _movedSmall;
    string _wheel = "", _drag = "";
    int _turned;
    bool _small;
    FightView _v = FightView.None;
    List<(CharacterId Id, string Name)> _mine = [];
    readonly Dictionary<string, CharacterId> _living = [];
    readonly HashSet<CharacterId> _here = [];
    /// <summary>The one who is in the fight, once it is on. The game rolls most faces when somebody is made, so only this one is right.</summary>
    protected override CharacterId? Living(string record) =>
        _v.Phase.Length > 0 && (_living.TryGetValue(Catalog.LeaderOf(record) + "-self", out var id) || _living.TryGetValue(record, out id)) ? id : null;
    IReadOnlyList<Choice>? _wanted;

    public string Id => "pickafight";

    public static Panel Add(ModContext c, Desk desk, Danger danger)
    {
        var panel = new Panel(desk, new Faces(c.Data, danger), [c.Population.FactionIndex(Catalog.ArmyA), c.Population.FactionIndex(Catalog.ArmyB)]);
        c.AddUi(panel);
        c.AddFrame(panel.Look);
        c.MeitouUi.AddNavButton("fight", "FIGHT", _ => s_open, _ => s_open = !s_open, "Pick a Fight");
        c.AddKeyAction("open", "Open Pick a Fight", _ => s_open = !s_open, Binding.Of(Key.F).With(KeyModifiers.Ctrl));
        return panel;
    }

    readonly Speed _speed = new();
    /// <summary>Between two armies: 0 to watch, else the army you fight beside.</summary>
    int _with;
    int _world = -1, _frames;
    bool _openNow;
    /// <summary>The classic interface shows its panel of your base, where the button would be.</summary>
    bool _town;

    /// <summary>The player is in the world, past making their character. The What's new window waits for it.</summary>
    public bool Playing { get; private set; }
    /// <summary>The What's new window. Ours lies above it, so ours waits until it is closed.</summary>
    public WhatsNewWindow? News { get; set; }

    /// <summary>What this machine's player sees, each frame. In a co-op game the fight comes from the server.</summary>
    void Look(ModFrame f)
    {
        int me = f.Snapshot.Viewer.Faction;
        _town = f.IsOpen("town");
        Playing = f.UiVisible && !f.IsOpen("editor") && f.Snapshot.Tick > 0;
        desk.View = (f.Snapshot.Extra<FightView>() ?? FightView.None).As(me);
        if (_speed.Frame(desk.View.Phase is "Arriving" or "Fighting", desk.View.Title, desk.View.Total + desk.View.OurTotal, f.Paused, f.Speed, f.Seconds) is { } line) Mod.Log(line);
        (desk.Lead, desk.Look) = (f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None, f.CameraTarget);
        if (s_open && _frames++ % 20 == 0)
        {
            _guest = !FacesEverywhere && desk.View.Host != 0 && desk.View.Host != FightView.Here;
            _living.Clear(); _here.Clear();
            foreach (var c in f.Snapshot.Characters)
            {
                _here.Add(c.Id);
                // The game frames a live portrait for a person's head, so a gorillo keeps the one from his poster.
                if (c.Faction >= 0 && armies.Contains(c.Faction) && !faces.Beast(c.RecordId)) _living.TryAdd(c.RecordId, c.Id);
            }
            _mine = [.. f.Snapshot.Characters.Where(c => c.IsPlayer && (!desk.View.Clans || c.Faction == me)).Select(c => (c.Id, c.Name)).OrderByDescending(c => c.Id == desk.Lead)];
        }
        // Once per game, and not while somebody still makes their character.
        if (desk.View.Fresh && f.WorldNumber != _world && f.UiVisible && !f.IsOpen("editor")) (_world, _openNow) = (f.WorldNumber, true);
    }

    public void Register(UiRegistration r)
    {
        Fresh(r);
        _click = r.RegisterAction("click", c => { if (c.Argument == "toggle") s_open = !s_open; else _clicked = c.Argument; });
        _wheel = r.RegisterAction("wheel", c => { if (c.Kind == UiEventKind.Wheel) _turned -= Math.Sign(c.Wheel); });
        _drag = r.RegisterAction("drag", c => { if (c.Kind != UiEventKind.Drag) return; if (_small) _movedSmall += c.Delta; else _moved += c.Delta; });
        r.Contribute(UiSlots.Overlay, Build);
        r.AddScreenControls("hud", "BuildButton", UiAnchorPlacement.Above, HudButton);
        r.AddScreenControls("town", "TownPanel", UiAnchorPlacement.Left, TownButton);
    }

    /// <summary>The classic interface's button, one place up from the build button, as other mods take the first.</summary>
    UiNode? HudButton(UiScreenContext c)
    {
        var a = c.Anchor;
        return _town || a.Y - 3 * a.Height < 0 ? null : FightButton(c, "hud", new(a.Width, a.Height * .6f, 0, -a.Height * 1.75f));
    }

    /// <summary>While you look at your base the game's panel of it covers that place, so the button stands beside the panel, at its foot.</summary>
    UiNode? TownButton(UiScreenContext c)
    {
        float w = c.Anchor.Width * .235f, h = c.Anchor.Height * .145f;
        return FightButton(c, "town", new(w, h, c.Anchor.Width - w - 4, c.Anchor.Height - h));
    }

    UiNode FightButton(UiScreenContext c, string key, UiPlacement place)
    {
        float s = Math.Clamp(c.Frame.Viewport.Height / 1080f, .6f, 2.5f);
        return new UiNode(_r.Key(key), UiNodeKind.Button)
        {
            Placement = place, Style = Style(new UiStyle { Text = s_open ? Gold : Ink, TextScale = .85f * s, TextAlign = "Center VCenter", Skin = "Kenshi_Button1Skin" }),
            Text = "FIGHT", Action = _click, Argument = "toggle", Tooltip = "Pick a Fight (Ctrl+F)",
        };
    }

    UiNode Build(UiFrameContext c)
    {
        if (_openNow) { (_openNow, s_open) = (false, true); Mode(1); }
        _v = desk.View;
        // Another clan's fight is none of your business until you ask.
        bool on = _v.Phase is "Arriving" or "Fighting" or "Cleaning" && !_v.Taken;
        if (!on) _more = false;
        // The results come up by themselves, also when the small window was closed.
        if (_wasOn && _v is { Phase: "Over", Taken: false }) s_open = true;
        _wasOn = on;
        // While they fight the window is small and lies under the game's own, so that you can see and give orders.
        _small = on && !_more;
        bool open = s_open && News?.IsOpen != true;
        var root = new UiNode(_r.Key("root")) { Pickable = false, Layer = _small || !open ? UiOverlayLayer.Hud : UiOverlayLayer.Popup };
        if (!open) { _clicked = ""; _turned = 0; return root; }
        Begin(c, root);
        _s = Math.Clamp(Math.Min(c.Viewport.Height / 1080f, c.Viewport.Width / (Wide + 20)), .5f, 2.5f);
        if (_v.Closed) Window(560, 150, "PICK A FIGHT", () => C(Pad, 70, 512, 40, "The owner of this clans server has fights turned off.", Ink));
        else if (_v.Taken) Taken();
        else if (_small) Live();
        else if (_v.Phase != "") Result();
        else if (_v is { OnlyBase: true, Base: null }) Window(640, 190, "PICK A FIGHT", () =>
        {
            C(Pad, 66, 592, 40, "On this server you can call a raid on your own base.", Ink); C(Pad, 104, 592, 40, _v.Note.Length > 0 ? _v.Note : "Build one first, then come back.", Soft);
        });
        else Setup();
        _clicked = ""; _turned = 0;
        return root;
    }

    /// <summary>What you see of another clan's fight.</summary>
    void Taken() => Window(700, 262, "PICK A FIGHT", () =>
    {
        const float w = 700 - 2 * Pad; bool over = _v.Phase is "Over" or "Cleaning";
        C(Pad, 62, w, 34, $"{(_v.By.Length > 0 ? _v.By : "Another clan")} {(over ? "had" : "has")} a fight on: {_v.Title}", Gold, .95f);
        T(Pad, 104, w * .4f, 26, _v.NameB == "You" ? "Their side" : _v.NameB.Replace(" and you", " and them"), Ink, .9f); Right(Pad + w * .4f, 104, w * .6f, 26, Count(_v.OurTotal, _v.OurStanding, _v.OurDead), Soft, .88f);
        T(Pad, 132, w * .4f, 26, _v.NameB == "You" ? "The army" : _v.NameA, Ink, .9f); Right(Pad + w * .4f, 132, w * .6f, 26, Count(_v.Total, _v.Standing, _v.Dead), Soft, .88f);
        C(Pad, 176, w, 28, "This server has one fight at a time.", Ink, .95f);
        C(Pad, 204, w, 28, over ? "It is over. Yours can start once it is cleaned up, in five minutes at most." : "Yours can start once this one is over and cleaned up.", Soft, .88f);
    });

    void Window(float w, float h, string title, Action draw, bool iron = true)
    {
        var view = _frame.Viewport;
        ref var moved = ref _small ? ref _movedSmall : ref _moved;
        float left = (view.Width - w * _s) / 2, top = (_small ? 12 : Math.Max(8, (872 - h) / 2)) * _s;
        float x = Math.Clamp(left + moved.X, 0, Math.Max(0, view.Width - w * _s)), y = Math.Clamp(top + moved.Y, 0, Math.Max(0, view.Height - h * _s));
        moved = new(x - left, y - top);
        // The game's panels are see-through, so there is a dark one behind.
        Box(x / _s + 4, y / _s + 4, w - 8, h - 8, Night);
        var box = Put(new UiNode(_r.Key("window")) { Placement = new(w * _s, h * _s, x, y), Style = Style(new UiStyle { Background = iron ? default : Night, Skin = iron ? "Kenshi_GenericWindowSkin" : "" }), Action = _wheel, Pointer = UiPointerEvents.Wheel });
        In(box, () =>
        {
            // The strip you drag it by comes first, so that it lies under the buttons.
            Put(new UiNode(_r.Key("head")) { Placement = P(0, 0, w - 60, 52), Action = _drag, Pointer = UiPointerEvents.Drag });
            draw();
            T(Pad + 2, 8, w - 120, 42, title, Ink, 1.2f, font: Paint);
            if (Button("close", w - 54, 12, 34, 34, "X")) s_open = false;
        });
    }

    void Mode(int mode) { _mode = mode; _editing = 0; _card = mode == 2; }

    // ---- before the fight

    void Setup()
    {
        // Your base is the first choice as soon as you have one, and a gauntlet that is on comes before both.
        if (_v.Base is null) { _baseSeen = false; if (_mode == 0) Mode(1); } else if (!_baseSeen) { _baseSeen = true; Mode(0); }
        if (_v.OnlyBase && _mode is 1 or 2) Mode(0);
        if (_v.Gauntlet is null) _runSeen = false; else if (!_runSeen) { _runSeen = true; Mode(3); }
        _wanted ??= [.. desk.Order(true, Rounds.Bosses).Reverse()];
        foreach (var p in _picks) p.Army ??= p == _picks[0] ? _wanted.FirstOrDefault() ?? desk.Raids.FirstOrDefault() : _wanted.Skip(1).FirstOrDefault() ?? desk.Raids.FirstOrDefault();
        if (_mode == 3) Window(Wide, 760, "", Gauntlet, false);
        else if (_mode == 4) Window(Wide, High, "PICK A FIGHT", Saved);
        else if (_card) Window(Wide, High, "", Card, false);
        else Window(Wide, High, "PICK A FIGHT", Browse);
    }

    void Modes(float x, float y, float w)
    {
        string[] names = [_v.Base is null ? "No base yet" : "Raid my base", "Raid my squad", "Two armies", "Gauntlet", Kept.Count > 0 ? $"Saved ({Kept.Count})" : "Saved"];
        float each = (w - 4 * Gap) / 5;
        for (int i = 0; i < 5; i++) if (Button("mode" + i, x + i * (each + Gap), y, each, Line, names[i], i == _mode, off: i == 0 && _v.Base is null || i is 1 or 2 && _v.OnlyBase)) Mode(i);
    }

    bool _sure;
    int People(Pick p) => Capped(Sizes[p.Size] == 0 ? p.Army?.Size ?? 0 : Sizes[p.Size]);
    int Capped(int people) => _v.Most > 0 ? Math.Min(people, _v.Most) : people;
    int Level(Choice c, int people) => desk.Level(c, people, _v.Battlefield);

    List<Choice> Shown(Pick p, out string who)
    {
        var all = p.Kind == Kind.Boss ? _wanted! : desk.Of(p.Kind);
        var factions = all.Select(c => c.Faction).Distinct().Order(StringComparer.Ordinal).ToList();
        p.Faction = Math.Clamp(p.Faction, 0, factions.Count);
        if (!_card)
        {
            int turn = _clicked == "f-" ? -1 : _clicked == "f+" ? 1 : 0;
            if (turn != 0) (p.Faction, p.First) = ((p.Faction + turn + factions.Count + 1) % (factions.Count + 1), 0);
        }
        string name = who = p.Faction == 0 ? "Every faction" : factions[p.Faction - 1];
        return [.. all.Where(c => p.Faction == 0 || c.Faction == name)];
    }

    /// <summary>The wanted board for the bosses, a list for the rest.</summary>
    void Browse()
    {
        var p = _picks[_editing];
        Modes(Pad, 66, 690);
        const float kind = (Wide - 768 - 2 * Gap) / 3;
        (string Id, string Name, Kind Kind)[] kinds = [("raids", "Raids", Kind.Raid), ("bosses", "Bosses", Kind.Boss), ("units", "Fighters", Kind.Unit)];
        for (int i = 0; i < 3; i++)
            if (Button(kinds[i].Id, 744 + i * (kind + Gap), 66, kind, Line, kinds[i].Name, p.Kind == kinds[i].Kind)) (p.Kind, p.Faction, p.First) = (kinds[i].Kind, 0, 0);
        var shown = Shown(p, out string who);
        if (p.Kind == Kind.Boss) Board(p, shown); else { List(p, shown); if (_v.Note.Length > 0) C(300, 8, 800, 42, _v.Note, Gold, 1.05f); }

        Button("f-", Pad, Low, 36, Line, "<"); C(Pad + 40, Low, 250, Line, who, Ink); Button("f+", Pad + 294, Low, 36, Line, ">");
        if (p.Kind == Kind.Boss)
        {
            Pages(p, shown.Count, 10, 500);
            Note(690, Low, 466, _mode == 2 ? $"Pick army {_editing + 1}." : "Pick a poster. The hardest come first.");
        }
        else if (_mode == 2) { if (Button("take", Wide - 274, Low - 12, 250, 58, $"PICK ARMY {_editing + 1}", big: true, size: 1.15f)) _card = true; }
        else { Count("n", p, 372, Low); From(560, Low, 240, true); Save(812, 82); Go(); }
    }

    void Note(float x, float y, float w, string otherwise) => T(x, y, w, Line, _v.Note.Length > 0 ? _v.Note : otherwise, _v.Note.Length > 0 ? Gold : Soft, .9f);

    void Pages(Pick p, int count, int each, float x)
    {
        int pages = Math.Max(1, (count + each - 1) / each), page = Math.Clamp(p.First / each, 0, pages - 1);
        if (Button("up", x - 130, Low, 36, Line, "<", off: page == 0)) page--;
        C(x - 90, Low, 130, Line, $"Page {page + 1} of {pages}", Soft, .9f);
        if (Button("down", x + 44, Low, 36, Line, ">", off: page == pages - 1)) page++;
        p.First = Math.Clamp(page + _turned, 0, pages - 1) * each;
    }

    void Board(Pick p, List<Choice> shown)
    {
        const float w = 218, h = 318;
        for (int i = 0; i < 10 && p.First + i < shown.Count; i++)
        {
            var b = shown[p.First + i]; bool on = b == p.Army;
            float x = Pad + i % 5 * (w + 10.5f), y = 118 + i / 5 * (h + 12);
            if (on) Box(x - 3, y - 3, w + 6, h + 6, Gold);
            In(Sheet(x, y, w, h, !on), () =>
            {
                C(0, 6, w, 50, "WANTED", Brown, .42f, Stamp);
                Face(faces.Lead(b, true), 39, 58, 140, paper: true);
                C(10, 202, w - 20, 26, faces.Who(b), Brown, 1.02f);
                C(10, 225, w - 20, 22, $"{faces.Place(b)}, {b.Size} strong", Faded, .78f);
                int money = faces.Bounty(b); C(10, 247, w - 20, 30, money > 0 ? $"c.{money:N0}" : "No bounty", Red, 1.1f, Paint);
                Swords(36, 281, 28, Level(b, b.Size), true);
            });
            if (Over("poster" + i, x, y, w, h, b.Faction)) { p.Army = b; p.Size = 0; _card = true; }
        }
        if (shown.Count == 0) C(Pad, 300, Wide - 2 * Pad, 40, "Nobody here.", Soft);
    }

    void List(Pick p, List<Choice> shown)
    {
        const int rows = 14; const float row = 46, w = 560;
        if (p.Army?.Kind != p.Kind) (p.Army, p.Size) = (shown.FirstOrDefault(), 0);
        Box(Pad, 114, w, rows * row + 4, new(0, 0, 0, .4f));
        Rows(p, shown, Pad + 2, 116, w - 48, rows, row);
        if (shown.Count > rows)
        {
            if (Button("up", Pad + w - 42, 116, 38, 40, "Up", size: .8f)) p.First -= rows;
            if (Button("down", Pad + w - 42, 116 + rows * row - 40, 38, 40, "Dn", size: .8f)) p.First += rows;
            C(Pad + w - 44, 116 + rows * row / 2 - 14, 42, 28, $"{p.First / rows + 1}/{(shown.Count + rows - 1) / rows}", Soft, .8f);
        }
        if (p.Army is not { } a) return;
        int people = People(p), level = Level(a, people); string lead = faces.Lead(a, _v.Battlefield);
        const float x = 600, sheet = Wide - x - Pad;
        In(Sheet(x, 114, sheet, rows * row + 4), () =>
        {
            Face(lead, 22, 20, 170, paper: true);
            T(212, 18, sheet - 232, 46, faces.Who(a), Brown, 1.5f, font: Paint);
            T(212, 66, sheet - 232, 26, a.Faction, Faded, 1); T(212, 92, sheet - 232, 26, $"{people} strong", Faded, 1);
            Swords(212, 128, 34, level, true); T(212, 160, 200, 28, Levels[level], Red, 1);
            float y = 208;
            if (a.Kind != Kind.Unit)
            {
                Box(22, y, sheet - 44, 2, Faded); T(22, y + 8, 400, 28, "Who shows up", Brown, 1.05f);
                Crew(faces.Crew(a, people, _v.Battlefield), 22, y + 42, sheet - 44, 5, 2, 82, true); y += 282;
            }
            if (!faces.Tape(lead).Any()) return;
            Box(22, y, sheet - 44, 2, Faded); T(22, y + 8, sheet - 44, 28, $"Tale of the tape: {faces.Name(lead)}", Brown, 1.05f);
            Tape(lead, 22, y + 42, sheet - 44, true);
        });
    }

    void Rows(Pick p, List<Choice> shown, float x, float y, float w, int rows, float row)
    {
        p.First = Math.Clamp(p.First + _turned * 3, 0, Math.Max(0, shown.Count - rows));
        for (int i = 0; i < rows && p.First + i < shown.Count; i++)
        {
            var c = shown[p.First + i]; bool on = c == p.Army; float at = y + i * row;
            Box(x, at, w, row - 3, on ? new(.36f, .13f, .07f, 1) : new(.13f, .115f, .1f, 1));
            Face(faces.Lead(c, _v.Battlefield), x + 1, at + 1, row - 5);
            T(x + row + 6, at - 1, w - row - 140, 26, faces.Who(c), on ? Gold : Ink, .95f);
            T(x + row + 6, at + 20, w - row - 140, 20, c.Kind == Kind.Unit ? c.Faction : $"{c.Faction}, {c.Size} strong", Soft, .75f);
            Swords(x + w - 116, at + 13, 21, Level(c, c.Size), false);
            if (Over("row" + i, x, at, w, row - 3)) (p.Army, p.Size) = (c, 0);
        }
    }

    void Crew(List<Member> crew, float x, float y, float w, int across, int down, float z, bool paper)
    {
        float each = w / across;
        for (int i = 0; i < Math.Min(crew.Count, across * down); i++)
        {
            var m = crew[i]; float left = x + i % across * each, top = y + i / across * (z + 34);
            if (i == across * down - 1 && crew.Count > across * down) { C(left, top + z / 2 - 14, each, 28, $"+{crew.Count - i} kinds", paper ? Brown : Soft); break; }
            Face(m.Id, left + (each - z) / 2, top, z, m.Named ? Gold : null, paper);
            if (!m.Named) { Box(left + (each + z) / 2 - 36, top + z - 24, 34, 22, new(0, 0, 0, .7f)); C(left + (each + z) / 2 - 36, top + z - 24, 34, 22, $"{m.Count}", Gold, .8f); }
            C(left, top + z + 2, each, 24, m.Name, paper ? Faded : Soft, .78f);
            Hint(left, top, each, z + 26, m.Named ? m.Name : $"{m.Count} {m.Name}");
        }
    }

    void Tape(string id, float x, float y, float w, bool paper)
    {
        float half = (w - 24) / 2, bar = half - 150; int i = 0;
        foreach (var (name, v) in faces.Tape(id))
        {
            float a = x + i % 2 * (half + 24), t = y + i / 2 * 30; i++;
            T(a, t, 106, 26, name, paper ? Brown : Soft, .88f);
            Box(a + 108, t + 7, bar, 13, new(0, 0, 0, paper ? .3f : .6f)); Box(a + 108, t + 7, bar * Math.Clamp(v, 0, 100) / 100, 13, v >= 90 ? Red : Amber);
            Right(a + 108 + bar, t, 42, 26, $"{v:0}", paper ? Brown : Ink, .92f);
        }
    }

    void Count(string id, Pick p, float x, float y)
    {
        if (Button(id + "-", x, y, 36, Line, "-", off: p.Size == 0)) p.Size--;
        C(x + 38, y, 74, Line, $"{People(p)}", Gold, 1.15f);
        if (Button(id + "+", x + 114, y, 36, Line, "+", off: p.Size == Sizes.Length - 1 || _v.Most > 0 && Sizes[p.Size] >= _v.Most)) p.Size++;
    }

    void From(float x, float y, float w, bool letters)
    {
        T(x, y, 56, Line, "From", Soft); float each = (w - 56 - 3 * 6) / 4;
        for (int i = 0; i < 4; i++) if (Button("side" + i, x + 56 + i * (each + 6), y, each, Line, letters ? Rules.Sides[i][..1] : Rules.Sides[i], i == _side)) _side = i;
    }

    void Go()
    {
        bool two = _mode == 2, huge = People(_picks[0]) > Rules.Huge || two && People(_picks[1]) > Rules.Huge;
        if (!huge) _sure = false;
        if (_sure)
        {
            Box(Wide - 744, Low - 62, 720, 44, new(.3f, .05f, .03f, 1));
            C(Wide - 740, Low - 60, 712, 40, "Over 1,000 on a side needs a very strong PC. The game can freeze or crash. Save first.", Ink, .9f);
        }
        if (!Button("go", Wide - 274, Low - 12, 250, 58, _sure ? "DO IT" : "FIGHT", big: true, size: 1.35f, off: _picks[0].Army is null) || _picks[0].Army is not { } army) return;
        if (huge && !_sure) { _sure = true; return; }
        _sure = false;
        desk.Press(Verb.Fight, _last = Picked(army));
    }

    /// <summary>The fight as it is picked now. The army beside you is always the second one, and each still comes from its own side.</summary>
    Ask Picked(Choice army) => _mode != 2 ? new(army, Sizes[_picks[0].Size], _mode == 0, _side)
        : _with == 1 ? new(_picks[1].Army!, Sizes[_picks[1].Size], false, (_side + 2) % 4) { Army2 = army, People2 = Sizes[_picks[0].Size], Join = true }
        : new(army, Sizes[_picks[0].Size], false, _side) { Army2 = _picks[1].Army, People2 = Sizes[_picks[1].Size], Join = _with > 0 };

    // ---- saved fights

    /// <summary>The fights this player keeps, the newest first, and the way to keep them for good.</summary>
    public List<SavedFight> Kept { get; set; } = [];
    public Action<List<SavedFight>>? Keep { get; set; }
    /// <summary>The last fight started from this window, so that the results can offer to keep it.</summary>
    Ask? _last;
    int _keptFirst, _dropping = -1, _daring = -1;

    static SavedFight Form(Ask a) => new(a.Army.Id, a.People, a.AtBase, a.Side, a.Army2?.Id ?? "", a.Army2 is null ? 0 : a.People2, a.Army2 is not null && a.Join);

    void Save(float x, float w) { if (_picks[0].Army is { } army && (_mode != 2 || _picks[1].Army is not null)) Save(Form(Picked(army)), x, Low, w, "Save", "Saved"); }

    void Save(SavedFight fight, float x, float y, float w, string ask, string done)
    {
        bool had = Kept.Contains(fight), full = !had && SavedFights.With(Kept, fight) is null;
        if (Button("save", x, y, w, Line, had ? done : full ? "List is full" : ask, had, off: had || full) && SavedFights.With(Kept, fight) is { } more) Store(more);
    }

    void Store(List<SavedFight> all) { Kept = all; _dropping = _daring = -1; Keep?.Invoke(all); }

    void Saved()
    {
        const int rows = 7; const float row = 92, w = Wide - 2 * Pad;
        Modes(Pad, 66, 690);
        if (_mode != 4) return;
        if (_v.Note.Length > 0) T(744, 66, Wide - 744 - Pad, Line, _v.Note, Gold, .9f);
        if (Kept.Count == 0)
        {
            C(Pad, 330, w, 40, "No saved fights yet.", Ink, 1.1f); C(Pad, 372, w, 34, "Set one up and press Save beside the FIGHT button. It is here in every game you load.", Soft);
            return;
        }
        int pages = (Kept.Count + rows - 1) / rows, page = Math.Clamp(_keptFirst / rows + _turned, 0, pages - 1);
        int before = page;
        for (int i = page * rows; i < Math.Min(Kept.Count, (page + 1) * rows); i++)
        {
            var k = Kept[i]; Choice? a = desk.Find(k.Army), b = k.Army2.Length > 0 ? desk.Find(k.Army2) : null; bool two = k.Army2.Length > 0, gone = a is null || two && b is null;
            float y = 116 + (i - page * rows) * row; int n = i - page * rows;
            Box(Pad, y, w, row - 6, new(.13f, .115f, .1f, 1));
            Face(a is null ? "" : faces.Lead(a, _v.Battlefield), Pad + 4, y + 4, row - 14); if (two) Face(b is null ? "" : faces.Lead(b, _v.Battlefield), Pad + 88, y + 4, row - 14);
            float text = Pad + (two ? 180 : 96), room = two ? 560 : 510;
            T(text, y + 8, room, 36, a is null ? "An army that isn't in this game" : two ? $"{faces.Who(a)} against {(b is null ? "an army that isn't in this game" : faces.Who(b))}" : faces.Who(a), gone ? Soft : Gold, 1.15f);
            int people = a is null ? 0 : Capped(k.People > 0 ? k.People : a.Size), people2 = b is null ? 0 : Capped(k.People2 > 0 ? k.People2 : b.Size);
            string from = Rules.Sides[k.Side].ToLowerInvariant();
            T(text, y + 44, room, 28, gone ? "The mod it came from is off. Turn it on to fight this again." : two ? $"{people} against {people2}. {(k.Join ? $"You fight beside {faces.Who(b!)}" : "You only watch")}. The first comes from the {from}."
                : $"{people} strong, {(k.AtBase ? "against your base" : "against your squad")}, from the {from}", Soft, .9f);
            if (!gone && !two) Swords(Pad + 620, y + 32, 24, Level(a!, people), false);

            float x = Wide - Pad - 358;
            bool closed = k.AtBase && _v.Base is null || _v.OnlyBase && !k.AtBase, huge = people > Rules.Huge || people2 > Rules.Huge, dare = _daring == i;
            if (!gone && Button("edit" + n, x, y + 24, 92, Line, "Change", size: .88f)) { Open(k, a!, b); return; }
            if (Button("drop" + n, x + 98, y + 24, 92, Line, _dropping == i ? "Sure?" : "Remove", _dropping == i, size: .88f))
            {
                if (_dropping == i) { Store([.. Kept.Where(o => o != k)]); return; }
                _dropping = i;
            }
            if (!gone && Button("start" + n, x + 196, y + 14, 156, 54, closed ? k.AtBase ? "No base yet" : "Own base only" : dare ? "DO IT" : "FIGHT", big: !closed, size: closed ? .88f : 1.15f, off: closed))
            {
                if (huge && !dare) _daring = i;
                else
                {
                    _daring = _dropping = -1;
                    desk.Press(Verb.Fight, _last = new Ask(a!, k.People, k.AtBase, k.Side) { Army2 = b, People2 = k.People2, Join = k.Join });
                }
            }
        }
        if (_daring >= 0) T(Pad, Low, 640, Line, "Over 1,000 on a side needs a very strong PC. The game can freeze or crash. Save first.", Gold, .9f);
        else T(Pad, Low, 640, Line, "They come as you saved them, and are here in every game you load.", Soft, .9f);
        if (pages > 1)
        {
            if (Button("up", Wide - Pad - 210, Low, 36, Line, "<", off: page == 0)) page--;
            C(Wide - Pad - 170, Low, 130, Line, $"Page {page + 1} of {pages}", Soft, .9f);
            if (Button("down", Wide - Pad - 36, Low, 36, Line, ">", off: page == pages - 1)) page++;
        }
        if (page != before || _turned != 0) _dropping = _daring = -1;
        _keptFirst = page * rows;
    }

    /// <summary>Puts a saved fight back in the window, to change it. The one in the list stays as it is.</summary>
    void Open(SavedFight k, Choice a, Choice? b)
    {
        Mode(b is not null ? 2 : k.AtBase ? 0 : 1);
        Set(_picks[0], a, k.People); if (b is not null) { Set(_picks[1], b, k.People2); _with = k.Join ? 2 : 0; }
        _side = k.Side; _card = b is not null || a.Kind == Kind.Boss;

        void Set(Pick p, Choice c, int people)
        {
            var all = c.Kind == Kind.Boss ? _wanted! : desk.Of(c.Kind);
            (p.Kind, p.Faction, p.Army) = (c.Kind, 0, c);
            p.Size = Math.Max(0, Array.IndexOf(Sizes, people)); p.First = Math.Max(0, all.ToList().IndexOf(c)) / 10 * 10;
        }
    }

    string You => _mode == 0 && _v.Base is { } home ? home : "Your squad";
    CharacterId? Me => _mine.Count > 0 ? _mine[0].Id : null;

    void Card()
    {
        bool two = _mode == 2; var a = _picks[0]; var b = _picks[1];
        if (a.Army is not { } army || b.Army is not { } army2) return;
        Picture("loading_screen9.dds", 0, 0, Wide, 430, UiImageCrop.Uv(0, .18f, 1, .83f)); Box(0, 0, Wide, 430, new(.05f, .02f, .01f, .42f));
        Box(0, 0, Wide, 56, new(.05f, .04f, .035f, .85f)); Box(0, 340, Wide, 90, new(.05f, .04f, .035f, .85f));
        T(Pad + 2, 8, 290, 42, "PICK A FIGHT", Ink, 1.2f, font: Paint); Modes(330, 10, 760);
        if (_mode != 2 && two || _mode >= 3) return;

        // Yours on the left. Between two armies the first is on the left.
        Choice left = army, right = two ? army2 : army; var other = two ? b : a;
        if (two) Face(faces.Lead(left, _v.Battlefield), 110, 74, 256, Gold); else Face(Me, 110, 74, 256, Green);
        Face(faces.Lead(right, _v.Battlefield), Wide - 366, 74, 256, Red);
        C(Wide / 2 - 200, 126, 400, 150, "VS", new(.85f, .16f, .09f, 1), 1.35f, Stamp);
        C(28, 344, 420, 46, two ? faces.Who(left) : You, two ? Gold : Ink, 1.3f, Paint);
        C(28, 386, 420, 30, two ? $"{left.Faction}, {People(a)} strong" : $"{_mine.Count} fighter{(_mine.Count == 1 ? "" : "s")}", Soft);
        C(Wide - 448, 344, 420, 46, faces.Who(right), Gold, 1.3f, Paint); C(Wide - 448, 386, 420, 30, $"{right.Faction}, {People(other)} strong", Soft);
        if (two)
        {
            float x = Wide / 2 - 132;
            if (Button("watch", x, 338, 264, 29, "I only watch", _with == 0, size: .85f)) _with = 0;
            if (Button("join1", x, 370, 264, 29, $"I fight beside {faces.Who(left)}", _with == 1, size: .85f)) _with = 1;
            if (Button("join", x, 402, 264, 29, $"I fight beside {faces.Who(right)}", _with == 2, size: .85f)) _with = 2;
            Half(0, a, Pad); Half(1, b, Wide / 2 + 12);
            From(Pad, Low, 420, false); T(456, Low, 330, Line, _v.Note.Length > 0 ? _v.Note : $"{faces.Who(left)} comes from the {Rules.Sides[_side].ToLowerInvariant()}.", _v.Note.Length > 0 ? Gold : Soft, .85f);
            Save(796, 98); Go();
            return;
        }
        int level = Level(right, People(a));
        Swords(Wide / 2 - 98, 352, 38, level, false); C(Wide / 2 - 130, 388, 260, 30, Levels[level], new(.9f, .3f, .2f, 1), 1.1f);

        if (Button("back", Pad, 446, 420, Line, "Back to the board")) { _card = false; return; }
        var shown = Shown(a, out _);
        Rows(a, shown, Pad, 492, 376, 6, 46);
        if (Button("up", Pad + 382, 492, 38, 40, "Up", size: .8f, off: a.First == 0)) a.First -= 6;
        if (Button("down", Pad + 382, 725, 38, 40, "Dn", size: .8f, off: a.First >= shown.Count - 6)) a.First += 6;
        T(476, 446, 680, Line, "WHO SHOWS UP", Ink, 1, font: Paint); Crew(faces.Crew(right, People(a), _v.Battlefield), 476, 488, 680, 6, 1, 96, false);
        T(476, 622, 680, 32, "TALE OF THE TAPE", Ink, 1, font: Paint); Tape(faces.Lead(right, true), 476, 658, 680, false);
        Note(476, 750, 680, "The boss is a double. The real one stays at home, safe.");
        T(Pad, Low, 100, Line, "How many", Soft); Count("n", a, 124, Low); From(330, Low, 450, false); Save(796, 98); Go();
    }

    /// <summary>One of two armies, under its picture.</summary>
    void Half(int which, Pick p, float x)
    {
        const float w = Wide / 2 - 36; var c = p.Army!; int people = People(p), level = Level(c, people);
        if (Button("army" + which, x, 444, 190, Line, $"Change army {which + 1}")) { (_editing, _card) = (which, false); return; }
        Count("n" + which, p, x + 206, 444); Swords(x + 370, 452, 22, level, false); Right(x + w - 62, 444, 62, Line, Levels[level], Soft, .85f);
        Crew(faces.Crew(c, people, _v.Battlefield), x, 494, w, 5, 1, 92, false);
        string lead = faces.Lead(c, _v.Battlefield || c.Kind == Kind.Boss);
        T(x, 626, w, 30, $"Tale of the tape: {faces.Name(lead)}", Ink, .95f); Tape(lead, x, 660, w, false);
    }

    // ---- the gauntlet

    void Gauntlet()
    {
        var g = _v.Gauntlet; IReadOnlyList<Choice?> q = g?.Queue ?? desk.Order(_v.Battlefield, _what);
        Picture("loading_screen10.dds", 0, 56, Wide, 380, UiImageCrop.Uv(0, .3f, 1, .87f)); Box(0, 56, Wide, 380, new(.05f, .02f, .015f, .55f));
        T(Pad + 2, 8, 290, 42, "THE GAUNTLET", Ink, 1.2f, font: Paint); Modes(330, 10, 760);
        if (_mode != 3) return;
        int at = g?.Round ?? 0;
        if (_runRound != at || _look >= q.Count) (_runRound, _look) = (at, Math.Min(at, q.Count - 1));
        if (Button("up", 6, 196, 26, 60, "<", off: _look <= 0)) _look--;
        if (Button("down", Wide - 32, 196, 26, 60, ">", off: _look >= q.Count - 1)) _look++;
        _look = Math.Clamp(_look + _turned, 0, Math.Max(0, q.Count - 1));

        for (int slot = -3; slot <= 3; slot++)
        {
            int i = _look + slot; if (i < 0 || i >= q.Count) continue;
            var c = q[i]; bool big = slot == 0, done = i < at; float z = big ? 256 : 126;
            float x = big ? Wide / 2 - 128 : Wide / 2 + slot * 140 + (slot < 0 ? -72 : 72) - z / 2, y = big ? 74 : 146;
            string name = c is null ? "No longer in the game" : faces.Who(c);
            Face(c is null ? "" : faces.Lead(c, _v.Battlefield), x, y, z, i == at && g is not null || big && g is null ? Gold : done ? new(.3f, .3f, .3f, 1) : c?.Kind == Kind.Boss ? Red : null, opacity: done ? .35f : 1);
            if (done) Cross(x + z * .13f, y + z * .13f, z * .74f);
            if (big)
            {
                C(x - 60, y + z + 2, z + 120, 44, name, Gold, 1.2f, Paint);
                C(x - 60, y + z + 44, z + 120, 26, c is null ? "" : $"Round {i + 1}. {c.Faction}, {c.Size} strong. {(done ? "Done" : Levels[Level(c, c.Size)])}", Ink, .9f);
            }
            else
            {
                C(x - 6, y + z + 4, z + 12, 24, name, done ? Soft : Ink, .82f); C(x - 6, y + z + 26, z + 12, 22, done ? $"{i + 1}. Done" : $"{i + 1}. {c?.Size} strong", Soft, .75f);
                if (Over("see" + (slot + 3), x, y, z, z)) _look = i;
            }
        }

        float each = (Wide - 2 * Pad) / Math.Max(1, q.Count);
        for (int i = 0; i < q.Count; i++)
        {
            bool boss = q[i]?.Kind == Kind.Boss;
            Box(Pad + i * each, boss ? 450 : 458, Math.Max(1, each - 2), boss ? 30 : 14, i < at ? Green : i == at && g is not null ? Gold : boss ? Red with { W = .8f } : new(.38f, .33f, .27f, 1));
            if (i == _look) Box(Pad + i * each, 484, Math.Max(1, each - 2), 4, Ink);
        }
        T(Pad, 492, 800, 26, "Tall marks are bosses. The easiest are on the left, the hardest on the right.", Soft, .85f);

        const float go = 688;
        if (g is null)
        {
            const float half = (Wide - 2 * Pad - 3 * Gap) / 2;
            if (_v.Base is null) _runAtBase = false; else if (_v.OnlyBase) _runAtBase = true;
            T(Pad, 528, 110, Line, "Where", Soft);
            if (Button("runbase", Pad + 110, 528, 215, Line, _v.Base is null ? "No base yet" : "At my base", _runAtBase, off: _v.Base is null)) _runAtBase = true;
            if (Button("runsquad", Pad + 333, 528, 215, Line, "At my squad", !_runAtBase, off: _v.OnlyBase)) _runAtBase = false;
            From(Pad + half + 24, 528, half - 24, false);
            T(Pad, 576, 110, Line, "Who", Soft);
            string[] what = ["Raids and bosses", "Only raids", "Only bosses"];
            for (int i = 0; i < 3; i++) if (Button("what" + i, Pad + 110 + i * 223, 576, 215, Line, what[i], i == (int)_what)) (_what, _look) = ((Rounds)i, 0);
            Note(Pad, 632, 760, "Take your time between rounds. Lose, and the same fight comes again.");
            T(Pad, go + 10, 700, Line, $"{q.Count} fights, one after the other", Ink, 1.05f);
            if (Button("run", Wide - 384, go, 360, 54, "START THE GAUNTLET", big: true, size: 1.2f)) desk.Press(Verb.Gauntlet, run: new AskGauntlet(_runAtBase, _side, _what));
            return;
        }
        T(Pad, 530, 1100, 32, $"{g.Won} won, {g.Lost} lost{(g.Skipped > 0 ? $", {g.Skipped} skipped" : "")}, {Clock(g.Seconds)} of fighting", Ink, 1.1f);
        T(Pad, 566, 1100, 30, $"At your {(g.AtBase ? "base" : "squad")}, from the {Rules.Sides[g.Side].ToLowerInvariant()}. It is kept in your save.", Soft, .95f);
        Note(Pad, 610, 1100, "");
        if (g.Done)
        {
            C(Wide / 2 - 400, 596, 800, 80, "THAT WAS THE LAST ONE", new(.85f, .16f, .09f, 1), .5f, Stamp);
            if (Button("runstop", Wide - 384, go, 360, 54, "FINISH", big: true, size: 1.2f)) desk.Press(Verb.Stop);
            return;
        }
        if (Button("runstop", Pad, go + 4, 220, 46, "End the gauntlet")) desk.Press(Verb.Stop);
        if (Button("skip", Pad + 228, go + 4, 220, 46, "Skip this one")) desk.Press(Verb.Skip);
        if (Button("next", Wide - 384, go, 360, 54, $"START ROUND {g.Round + 1}", big: true, size: 1.2f)) desk.Press(Verb.Next);
    }

    static string Clock(double s) => s >= 3600 ? $"{(int)s / 3600}:{(int)s / 60 % 60:00}:{(int)s % 60:00}" : $"{(int)s / 60}:{(int)s % 60:00}";

    // ---- the fight

    string Title => _v is { IsRound: true, Gauntlet: { } g } ? $"Round {Math.Clamp(_v is { Phase: "Over", Winner: "You win" } ? g.Round : g.Round + 1, 1, g.Queue.Count)} of {g.Queue.Count}: {_v.A?.Name}" : _v.B is { } b ? $"{_v.A?.Name} against {b.Name}" : _v.A?.Name ?? _v.Title;
    static string Count(int total, int standing, int dead) => $"{standing} standing, {Math.Max(0, total - standing - dead)} down, {dead} dead";

    void Live() => Window(620, 206, "", () =>
    {
        const float w = 572;
        T(Pad, 10, 500, 32, Title, Gold, 1.02f);
        T(Pad, 42, 380, 26, $"{(_v.Phase switch { "Arriving" => _v.Seconds < 10 ? "They are on their way" : $"They are waiting. Look at {_v.Where}", "Cleaning" => "Cleaning up", _ => "Fighting" })}, {Clock(_v.Seconds)}", Ink, .95f);
        Right(Pad + 300, 42, w - 300, 26, _v.By.Length > 0 ? $"Called by {_v.By}" : "", Soft, .85f);
        T(Pad, 70, 270, 24, _v.NameB, Ink, .9f); Right(Pad + 270, 70, w - 270, 24, Count(_v.OurTotal, _v.OurStanding, _v.OurDead), Soft, .85f); Bar(Pad, 94, w, 14, _v.OurTotal, _v.OurStanding, _v.OurDead);
        T(Pad, 110, 270, 24, _v.NameA, Ink, .9f); Right(Pad + 270, 110, w - 270, 24, Count(_v.Total, _v.Standing, _v.Dead), Soft, .85f); Bar(Pad, 134, w, 14, _v.Total, _v.Standing, _v.Dead);
        const float third = (w - 2 * Gap) / 3;
        if (Button("more", Pad, 158, third, 34, "Who does what", size: .88f)) _more = true;
        if (Button("again", Pad + third + Gap, 158, third, 34, _v.IsRound ? "Restart the round" : "Rematch", off: _v.Phase == "Cleaning" || !_v.CanRematch, size: .88f)) desk.Press(Verb.Rematch);
        if (Button("clean", Pad + 2 * (third + Gap), 158, third, 34, "Stop and clean up", off: _v.Phase == "Cleaning", size: .88f)) desk.Press(Verb.Clean);
    });

    void Result() => Window(980, 740, "", () =>
    {
        const float wide = 980, w = wide - 2 * Pad, half = (w - 24) / 2;
        bool over = _v.Phase == "Over", won = _v.Winner == "You win", withYou = _v.B is null || _v.NameB.EndsWith(" and you", StringComparison.Ordinal);
        bool sideB = won || _v.B is not null && _v.Winner.StartsWith(_v.NameB, StringComparison.Ordinal);
        T(Pad + 2, 8, w - 60, 42, Title, Ink, 1.15f, font: Paint);
        if (withYou) Face(Me, Pad, 64, 160, Green); else Face(_v.B is { } b ? faces.Lead(b, _v.Battlefield) : "", Pad, 64, 160, Green);
        Face(_v.A is { } a ? faces.Lead(a, _v.Battlefield) : "", wide - Pad - 160, 64, 160, Red, opacity: over && sideB ? .4f : 1);
        string big = !over ? "FIGHTING" : _v.B is null ? won ? "VICTORY" : _v.Winner == "The army wins" ? "DEFEAT" : "DRAW" : _v.Winner is "Nobody is left standing" or "They never met" or "They never got here" ? "DRAW" : sideB ? $"{faces.Who(_v.B)}" : _v.A is { } one ? faces.Who(one) : "";
        C(200, 66, wide - 400, 96, big.ToUpperInvariant(), won ? Gold : new(.85f, .16f, .09f, 1), .85f, Stamp);
        C(200, 160, wide - 400, 30, over ? _v.Winner : "Still going", Ink, 1.05f);
        C(200, 190, wide - 400, 28, Clock(_v.Seconds) + (_v.By.Length > 0 ? $", called by {_v.By}" : ""), Soft, .95f);

        Side(Pad, _v.NameB, _v.OurTotal, _v.OurStanding, _v.OurDead); Side(Pad + half + 24, _v.NameA, _v.Total, _v.Standing, _v.Dead);
        In(Sheet(Pad, 314, w, 320), () =>
        {
            T(20, 10, 400, 32, "TOP FIGHTERS", Brown, 1, font: Paint);
            if (_v.Top.Count == 0) T(20, 50, 400, 30, "Nobody yet", Faded);
            float each = (w - 52) / 2;
            for (int i = 0; i < Math.Min(8, _v.Top.Count); i++)
            {
                var k = _v.Top[i]; float x = 20 + i / 4 * (each + 12), y = 48 + i % 4 * 64;
                Box(x, y, each, 60, new(.2f, .13f, .08f, .13f)); C(x + 2, y, 34, 60, $"{i + 1}", Brown, 1.15f, Paint);
                if (_here.Contains(k.Id) && (k.Ours || !faces.Beast(Known(k)))) Face(k.Id, x + 38, y + 2, 56, k.Ours ? null : new(.23f, .17f, .12f, 1), true);
                else if (k.Ours) Face(_mine.Where(m => m.Name == k.Name || k.Name.StartsWith(m.Name + " ", StringComparison.Ordinal)).OrderByDescending(m => m.Name.Length).Select(m => (CharacterId?)m.Id).FirstOrDefault(), x + 38, y + 2, 56, paper: true); else Face(Known(k), x + 38, y + 2, 56, paper: true);
                T(x + 104, y + 4, each - 110, 28, k.Name + (k.Ours ? " (yours)" : ""), k.SideB ? new(.16f, .3f, .07f, 1) : new(.55f, .08f, .04f, 1), 1);
                T(x + 104, y + 30, each - 110, 24, $"{k.Downed} knocked out, {k.Killed} killed", Brown, .85f);
            }
        });
        bool round = _v is { IsRound: true, Gauntlet: not null };
        bool keep = !round && _last is not null && _last.Army.Id == _v.A?.Id && _last.Army2?.Id == _v.B?.Id;
        if (keep) Save(Form(_last!), wide - Pad - 190, 636, 190, "Save this fight", "Saved");
        T(Pad, 640, keep ? w - 200 : w, 30, _v.Note.Length > 0 ? _v.Note : "Clean up takes back what you looted. Do it before you take this mod out.", _v.Note.Length > 0 ? Gold : Soft, .9f);

        const float third = (w - 2 * Gap) / 3, y0 = 678;
        if (Button("clean", Pad, y0, third, 44, over ? "Clean up" : "Stop and clean up")) desk.Press(Verb.Clean);
        if (!over) { if (Button("less", Pad + third + Gap, y0, third, 44, "Make it small")) _more = false; }
        if (round && over)
        {
            // Nothing is taken away until you press it, so there is time to loot and patch up.
            var g = _v.Gauntlet!;
            T(Pad + third + Gap, y0, third, 44, g.Done ? "You beat them all" : won ? $"Next: {(g.Next is { } n ? faces.Who(n) : "")}, {g.Next?.Size} strong" : "The same fight comes again", Soft, .9f, "Center VCenter");
            if (Button("next", Pad + 2 * (third + Gap), y0 - 4, third, 52, won ? "NEXT ROUND" : "TRY AGAIN", big: true, size: 1.15f, off: g.Done)) desk.Press(Verb.Next);
        }
        else if (Button("again", Pad + 2 * (third + Gap), y0 - 4, third, 52, round ? "RESTART THE ROUND" : "REMATCH", big: true, size: 1.15f, off: !_v.CanRematch)) desk.Press(Verb.Rematch);

        void Side(float x, string who, int total, int standing, int dead)
        {
            T(x, 240, half * .42f, 28, who, Ink, 1.05f); Right(x + half * .42f, 240, half * .58f, 28, Count(total, standing, dead), Soft, .9f);
            Bar(x, 272, half, 26, total, standing, dead);
        }
    }, true);

    /// <summary>The record of one of an army's fighters, from the name and number the results give it.</summary>
    string Known(Killer k)
    {
        if ((k.SideB ? _v.B : _v.A) is not { } army) return "";
        var crew = faces.Crew(army, k.SideB ? _v.OurTotal : _v.Total, _v.Battlefield);
        string plain = k.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd();
        return (crew.FirstOrDefault(m => m.Name == k.Name) ?? crew.FirstOrDefault(m => m.Name == plain) ?? crew.FirstOrDefault(m => k.Name.StartsWith(m.Name, StringComparison.Ordinal)))?.Id ?? "";
    }
}
