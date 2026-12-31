using Meitou.Simulation;
using Meitou.Simulation.Network;
using Meitou.Simulation.Player;

namespace PickAFight;

public enum Verb : byte { Fight, Gauntlet, Next, Skip, Stop, Rematch, Clean }

/// <summary>A button, on its way to the world: this machine's own, or the server's in a co-op game.</summary>
public sealed record Press(Verb Verb) : SimCommand
{
    /// <summary>What to fight, for <see cref="Verb.Fight"/>.</summary>
    public Ask? Ask { get; init; }
    /// <summary>For <see cref="Verb.Gauntlet"/>.</summary>
    public AskGauntlet? Run { get; init; }
    /// <summary>Who the player has selected, and where they look: the fight comes there.</summary>
    public CharacterId Lead { get; init; } = CharacterId.None;
    public float X { get; init; }
    public float Z { get; init; }

    /// <summary>On a clans server the server's owner decides.</summary>
    public static bool Allowed(World world, Settings settings) => !Clans(world) || settings.Where != Rules.Clans.Off;

    /// <summary>Every player has a faction of their own.</summary>
    public static bool Clans(World world) => world.Players.Mode == PlayerMode.FreeClans;
}

/// <summary>Fights go by their place in the lists, which are the same on every machine: the game lets nobody in with other mods.</summary>
sealed class PressCodec(Desk desk) : ICommandCodec<Press>
{
    public void Write(BinaryWriter w, Press p)
    {
        w.Write((byte)p.Verb); w.Write(p.Lead.Slot); w.Write(p.Lead.Generation); w.Write(p.X); w.Write(p.Z);
        if (p is { Verb: Verb.Fight, Ask: { } a })
        {
            w.Write(desk.Number(a.Army)); w.Write(a.People); w.Write(a.AtBase); w.Write((byte)a.Side);
            w.Write(desk.Number(a.Army2)); w.Write(a.People2); w.Write(a.Join);
        }
        else if (p is { Verb: Verb.Gauntlet, Run: { } g }) { w.Write(g.AtBase); w.Write((byte)g.Side); w.Write((byte)g.What); }
    }

    public Press Read(BinaryReader r, long tick)
    {
        var verb = (Verb)r.ReadByte();
        if (!Enum.IsDefined(verb)) throw new InvalidDataException("no such button");
        var p = new Press(verb) { Tick = tick, Lead = new(r.ReadInt32(), r.ReadInt32()), X = r.ReadSingle(), Z = r.ReadSingle() };
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Z)) throw new InvalidDataException("no such place");
        if (verb == Verb.Fight)
        {
            var army = desk.At(r.ReadUInt16()) ?? throw new InvalidDataException("no such army");
            return p with { Ask = new Ask(army, People(r), r.ReadBoolean(), Side(r)) { Army2 = desk.At(r.ReadUInt16()), People2 = People(r), Join = r.ReadBoolean() } };
        }
        if (verb != Verb.Gauntlet) return p;
        bool atBase = r.ReadBoolean(); int side = Side(r); var what = (Rounds)r.ReadByte();
        return Enum.IsDefined(what) ? p with { Run = new AskGauntlet(atBase, side, what) } : throw new InvalidDataException("no such rounds");
    }

    static int People(BinaryReader r) => Math.Clamp(r.ReadInt32(), 0, Rules.MostFighters);
    static int Side(BinaryReader r) => r.ReadByte() is < 4 and var side ? side : throw new InvalidDataException("no such side");
}

/// <summary>The fight as the window shows it, from the server to everyone.</summary>
sealed class ViewCodec(Desk desk) : ISnapshotExtraCodec<FightView>
{
    public void Write(BinaryWriter w, FightView v)
    {
        foreach (string s in new[] { v.Phase, v.Title, v.Where, v.Winner, v.Note, v.Base ?? "", v.NameA, v.NameB, v.By }) w.Write(s);
        foreach (int n in new[] { v.Total, v.Standing, v.Dead, v.OurTotal, v.OurStanding, v.OurDead }) w.Write(n);
        w.Write(v.Seconds);
        foreach (bool b in new[] { v.CanRematch, v.Base is not null, v.Battlefield, v.IsRound, v.Fresh, v.Closed, v.Gauntlet is not null }) w.Write(b);
        w.Write(v.Host); w.Write(desk.Number(v.A)); w.Write(desk.Number(v.B));
        w.Write(v.Clans); w.Write(v.OnlyBase); w.Write(v.Most); w.Write(v.Clan); w.Write((ushort)v.Sides.Count);
        foreach (var side in v.Sides) { w.Write(side.Faction); w.Write(side.Base is not null); w.Write(side.Base ?? ""); w.Write(side.Run is not null); if (side.Run is { } own) Run(w, own); }
        w.Write((byte)v.Top.Count);
        foreach (var k in v.Top) { w.Write(k.Name); w.Write(k.Ours); w.Write(k.SideB); w.Write(k.Downed); w.Write(k.Killed); w.Write(k.Id.Slot); w.Write(k.Id.Generation); }
        if (v.Gauntlet is { } g) Run(w, g);
    }

    void Run(BinaryWriter w, GauntletView g)
    {
        w.Write((ushort)g.Queue.Count);
        foreach (var c in g.Queue) w.Write(desk.Number(c));
        foreach (int n in new[] { g.Round, g.Won, g.Lost, g.Skipped, g.Side }) w.Write(n);
        w.Write(g.AtBase); w.Write(g.Seconds);
    }

    public FightView Read(BinaryReader r)
    {
        string[] s = [.. Enumerable.Range(0, 9).Select(_ => r.ReadString())]; int[] n = [.. Enumerable.Range(0, 6).Select(_ => r.ReadInt32())];
        double seconds = r.ReadDouble(); bool[] b = [.. Enumerable.Range(0, 7).Select(_ => r.ReadBoolean())];
        int host = r.ReadInt32(); Choice? one = desk.At(r.ReadUInt16()), other = desk.At(r.ReadUInt16());
        bool clans = r.ReadBoolean(), onlyBase = r.ReadBoolean(); int most = r.ReadInt32(), clan = r.ReadInt32();
        var sides = new Side[r.ReadUInt16()];
        for (int i = 0; i < sides.Length; i++)
        {
            int faction = r.ReadInt32(); bool based = r.ReadBoolean(); string home = r.ReadString();
            sides[i] = new(faction, based ? home : null, r.ReadBoolean() ? Run(r) : null);
        }
        var top = new Killer[r.ReadByte()];
        for (int i = 0; i < top.Length; i++) top[i] = new(r.ReadString(), r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32(), r.ReadInt32(), new(r.ReadInt32(), r.ReadInt32()));
        var run = b[6] ? Run(r) : null;
        return new(s[0], s[1], s[2], n[0], n[1], n[2], n[3], n[4], n[5], s[3], seconds, s[4], top, b[0], b[1] ? s[5] : null, s[6], s[7], b[2], run, b[3]) { Host = host, A = one, B = other, By = s[8], Fresh = b[4], Closed = b[5], Clans = clans, OnlyBase = onlyBase, Most = most, Clan = clan, Sides = sides };
    }

    GauntletView Run(BinaryReader r)
    {
        var queue = new Choice?[r.ReadUInt16()];
        for (int i = 0; i < queue.Length; i++) queue[i] = desk.At(r.ReadUInt16());
        int[] g = [.. Enumerable.Range(0, 5).Select(_ => r.ReadInt32())];
        return new(queue, g[0], g[1], g[2], g[3], r.ReadBoolean(), g[4], r.ReadDouble());
    }
}
