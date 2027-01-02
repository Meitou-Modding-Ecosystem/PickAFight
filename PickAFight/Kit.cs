using System.Numerics;
using Meitou.Content;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Simulation;

namespace PickAFight;

/// <summary>The pieces the window is drawn with, in units of a screen 1080 high. Every picture is the game's own, read from the player's install.</summary>
abstract class Kit
{
    protected static readonly Vector4 Ink = new(.93f, .9f, .83f, 1), Soft = new(.7f, .66f, .58f, 1), Gold = new(.98f, .8f, .36f, 1), Brown = new(.17f, .11f, .06f, 1), Faded = new(.29f, .19f, .11f, 1),
        Red = new(.74f, .13f, .08f, 1), Green = new(.47f, .55f, .27f, 1), Amber = new(.72f, .56f, .2f, 1), DarkRed = new(.55f, .13f, .08f, 1), Paper = new(.74f, .65f, .5f, 1), Night = new(.055f, .048f, .042f, 1), Warm = new(1, .42f, .32f, 1);
    protected const string Stamp = "Kenshi_UI_Messages", Paint = "Kenshi_PaintedTextFont_Large", Body = "Kenshi_StandardFont_Medium";
    static readonly Lazy<string> Art = new(() => GameInstall.Locate() is { } i ? Path.Combine(i.DataDirectory, "gui", "gfx") : "");

    protected UiRegistration _r = null!;
    protected UiFrameContext _frame = null!;
    protected float _s = 1;
    /// <summary>Whether this Meitou can draw the faces of game records for somebody who joined a server. Releases carry their version, a build of one's own is newer.</summary>
    protected static readonly bool FacesEverywhere = typeof(World).Assembly.GetName().Version is { } v && v >= new Version(0, 61);
    /// <summary>Set for somebody who joined a server of an older Meitou: it has no faces of game records there, only of people who are in the world.</summary>
    protected bool _guest;
    /// <summary>Somebody in the world who was made from that record.</summary>
    protected virtual CharacterId? Living(string record) => null;
    protected string _click = "", _clicked = "";
    protected UiNode _at = null!;
    int _n;
    readonly Dictionary<UiStyle, string> _styles = [];
    readonly Dictionary<(string, int, int, string), (string, float)> _fits = [];

    protected void Fresh(UiRegistration r) { _r = r; _styles.Clear(); _fits.Clear(); }
    protected void Begin(UiFrameContext c, UiNode root) { _frame = c; _n = 0; _at = root; }

    protected UiPlacement P(float x, float y, float w, float h) => new(w * _s, h * _s, x * _s, y * _s);
    string Next => _r.Key("n" + _n++);

    protected string Style(UiStyle s)
    {
        if (!_styles.TryGetValue(s, out var name)) { _styles[s] = name = "look" + _styles.Count; _r.RegisterStyle(name, s); }
        return _r.Key(name);
    }

    protected UiNode Put(UiNode n) { _at.Children.Add(n); return n; }
    protected void In(UiNode n, Action draw) { var was = _at; _at = n; draw(); _at = was; }

    protected UiNode Box(float x, float y, float w, float h, Vector4? fill = null, string skin = "", Vector4? tint = null) =>
        Put(new UiNode(Next) { Placement = P(x, y, w, h), Style = Style(new UiStyle { Background = fill ?? default, Skin = skin }), Tint = tint, Pickable = false });

    protected UiNode Sheet(float x, float y, float w, float h, bool dim = false)
    {
        Box(x + 5, y + 5, w - 10, h - 10, dim ? Paper * new Vector4(.84f, .84f, .84f, 1) : Paper);
        return Box(x, y, w, h, skin: "Kenshi_GenericTextBoxSkin", tint: new(1, .95f, .85f, .65f));
    }

    /// <summary>Text that shrinks a little to fit its box, and is cut off when that isn't enough.</summary>
    protected void T(float x, float y, float w, float h, string text, Vector4 colour, float size = 1, string align = "Left VCenter", string font = Body)
    {
        if (text.Length == 0) return;
        // Meitou's own interface has one display face, always in the middle and shrunk to fit by itself. Any other font becomes its plain one there.
        if (_frame.Mode == UiMode.Meitou && align[0] == 'C' && font != Body) (font, size) = ("Kenshi_BigText", size * (font == Stamp ? 5.2f : 1.25f));
        else (text, size) = Fit(text, w, size, font);
        Put(new UiNode(Next, UiNodeKind.Label) { Placement = P(x, y, w, h), Text = text, Style = Style(new UiStyle { Text = colour, FontName = font, TextScale = size * _s, TextAlign = align }) });
    }
    protected void C(float x, float y, float w, float h, string text, Vector4 colour, float size = 1, string font = Body) => T(x, y, w, h, text, colour, size, "Center VCenter", font);
    protected void Right(float x, float y, float w, float h, string text, Vector4 colour, float size = 1) => T(x, y, w, h, text, colour, size, "Right VCenter");

    (string, float) Fit(string text, float w, float size, string font)
    {
        var key = (text, (int)(w * _s), (int)(size * _s * 100), font);
        if (_fits.TryGetValue(key, out var had)) return had;
        if (_fits.Count > 4000) _fits.Clear();
        float room = w * _s, wide = _frame.Measure(text, font, size * _s).X;
        if (wide <= room) return _fits[key] = (text, size);
        float small = size * Math.Max(.8f, room / wide * .98f);
        string cut = text;
        while (cut.Length > 3 && _frame.Measure(cut == text ? cut : cut + "...", font, small * _s).X > room) cut = cut[..^1].TrimEnd();
        return _fits[key] = (cut == text ? text : cut + "...", small);
    }

    protected bool Button(string id, float x, float y, float w, float h, string text, bool on = false, bool off = false, float size = .95f, bool big = false)
    {
        (text, size) = Fit(text, w - 16, size, big ? Paint : Body);
        Put(new UiNode(_r.Key(Named(id)), UiNodeKind.Button)
        {
            Placement = P(x, y, w, h), Text = text, Action = _click, Argument = id, Enabled = !off, Tint = big ? off ? Warm with { W = .5f } : Warm : null,
            Style = Style(new UiStyle { Text = off ? Soft with { W = .45f } : on ? Gold : Ink, FontName = big ? Paint : Body, TextScale = size * _s, TextAlign = "Center VCenter", Skin = "Kenshi_Button1Skin" }),
        });
        return !off && _clicked == id;
    }

    /// <summary>Makes a whole poster or row clickable. Drawn over it, so it comes last.</summary>
    protected bool Over(string id, float x, float y, float w, float h, string tip = "")
    {
        Put(new UiNode(_r.Key(Named(id)), UiNodeKind.Button) { Placement = P(x, y, w, h), Action = _click, Argument = id, Tooltip = tip, Style = Style(new UiStyle { Hover = new(1, .85f, .5f, .13f) }) });
        return _clicked == id;
    }

    protected void Hint(float x, float y, float w, float h, string tip) => Put(new UiNode(Next) { Placement = P(x, y, w, h), Tooltip = tip });

    static string Named(string id) => "b" + id.Replace("+", "more").Replace("-", "less");

    protected void Picture(string file, float x, float y, float w, float h, UiImageCrop crop, float opacity = 1, Vector4? tint = null)
    {
        if (Art.Value.Length > 0)
            Put(new UiNode(Next, UiNodeKind.Image) { Placement = P(x, y, w, h), Image = Path.Combine(Art.Value, file), ImageCrop = crop, Opacity = opacity, Tint = tint });
    }

    protected void Swords(float x, float y, float w, int count, bool paper)
    {
        for (int i = 0; i < 5; i++)
            Picture("Kenshi_UI.png", x + i * w * 1.05f, y, w, w * .8f, UiImageCrop.Pixels(949, 82, 48, 33), i < count ? 1 : .18f, paper ? new(.3f, .12f, .07f, 1) : new(1, .8f, .5f, 1));
    }

    protected void Cross(float x, float y, float z) => Picture("Kenshi_UI.png", x, y, z, z, UiImageCrop.Pixels(1412, 27, 22, 26), 1, new(.95f, .12f, .06f, 1));

    protected void Face(string id, float x, float y, float z, Vector4? edge = null, bool paper = false, float opacity = 1)
    {
        Frame_(x, y, z, edge ?? (paper ? new(.23f, .17f, .12f, 1) : new(.32f, .22f, .14f, 1)), paper);
        if (id.Length == 0) return;
        if (Living(id) is { } one)
        {
            Put(new UiNode(Next, UiNodeKind.Image) { Placement = P(x + 2, y + 2, z - 4, z - 4), PortraitOf = one, Opacity = opacity });
            return;
        }
        if (_guest)
        {
            Picture("Kenshi_UI.png", x + z * .2f, y + z * .26f, z * .6f, z * .48f, UiImageCrop.Pixels(949, 82, 48, 33), .45f * opacity, paper ? new(.3f, .12f, .07f, 1) : new(1, .8f, .5f, 1));
            return;
        }
        Put(new UiNode(Next, UiNodeKind.Image) { Placement = P(x + 2, y + 2, z - 4, z - 4), Portrait = id, Opacity = opacity });
    }

    protected void Face(CharacterId? id, float x, float y, float z, Vector4? edge = null, bool paper = false)
    {
        Frame_(x, y, z, edge ?? new(.28f, .34f, .2f, 1), paper);
        if (id is { } one) Put(new UiNode(Next, UiNodeKind.Image) { Placement = P(x + 2, y + 2, z - 4, z - 4), PortraitOf = one });
    }

    void Frame_(float x, float y, float z, Vector4 edge, bool paper) { Box(x, y, z, z, edge); Box(x + 2, y + 2, z - 4, z - 4, paper ? new(.52f, .45f, .36f, 1) : new(.13f, .115f, .1f, 1)); }

    /// <summary>One side's people as a bar: standing, down, dead.</summary>
    protected void Bar(float x, float y, float w, float h, int total, int standing, int dead)
    {
        Box(x, y, w, h, new(0, 0, 0, .6f)); x += 2; y += 2; w -= 4; h -= 4;
        float up = w * standing / Math.Max(1, total), gone = w * dead / Math.Max(1, total), down = Math.Max(0, w - up - gone);
        if (total == 0) return;
        if (up > 0) Box(x, y, up, h, Green);
        if (down > .5f) Box(x + up, y, down, h, Amber);
        if (gone > 0) Box(x + w - gone, y, gone, h, DarkRed);
    }
}
