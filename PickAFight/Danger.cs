using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;

namespace PickAFight;

/// <summary>What one kind of fighter is worth: the hurt it does and the hurt it takes, both against the same middling opponent.</summary>
public readonly record struct Worth(double Hurt, double Holds, bool Fists, bool Animal);

/// <summary>Rates raids by how hard they are, from their fighters' skills, weapons or fists, armour and numbers. Reads the player's own game data.</summary>
public sealed class Danger(GameDatabase db)
{
    /// <summary>The opponent everybody is measured against.</summary>
    const float FoeSkill = 45;
    readonly CombatConstants _c = CombatConstants.FromDatabase(db);
    readonly Dictionary<string, Worth?> _worth = new(StringComparer.Ordinal);

    public Worth? Of(string id)
    {
        if (!_worth.TryGetValue(id, out var w)) _worth[id] = w = db.Find(id) is { } r ? Rate(r) : null;
        return w;
    }

    public float[] Stats(GameRecord r) => r.GetReferences("stats").Select(x => db.Find(x.TargetStringId)).FirstOrDefault(x => x is not null) is { } set ? StatsData.Read(set)
        : CharacterStats.FromGroups(r.GetInt("combat stats"), r.GetInt("unarmed stats"), r.GetInt("stealth stats"), r.GetInt("ranged stats"), r.GetInt("strength"));

    /// <summary>The better of a fighter's attack and martial arts.</summary>
    public float Skill(GameRecord r) { var s = Stats(r); return Math.Max(s[(int)StatsEnumerated.MeleeAttack], s[(int)StatsEnumerated.MartialArts]); }

    /// <summary>How many a squad brings on average.</summary>
    public double People(string template) => Members(template).Sum(m => m.Count);

    Worth? Rate(GameRecord r)
    {
        bool animal = r.Type == FcsRecordType.AnimalCharacter;
        if (!animal && r.Type != FcsRecordType.Character) return null;
        float[] s = Stats(r);
        float S(StatsEnumerated k) => s[(int)k];
        float ma = S(StatsEnumerated.MartialArts), dex = S(StatsEnumerated.Dexterity), str = S(StatsEnumerated.Strength), tough = S(StatsEnumerated.Toughness);

        // Fists are a weapon of their own: they grow with martial arts, toughness and strength together.
        var arms = new List<(double Share, double Hurt, double Hit, double Block)>();
        foreach (var x in r.GetReferences("weapons"))
        {
            if (x.Values.Value0 <= 0 || db.Find(x.TargetStringId) is not { Type: FcsRecordType.Weapon } rec) continue;
            var w = WeaponData.From(rec);
            if (w.IsUnarmed) continue;
            foreach (var (share, quality, maker) in Makers(r))
            {
                var gun = WeaponInstance.Create(quality, w, maker, null, _c);
                float skill = S(gun.Skill);
                var p = DamageFormulas.Packet(skill, dex, str, gun, TargetKind.Human, null, 1, _c);
                arms.Add((share * (x.Values.Value2 <= 0 ? 100 : x.Values.Value2), p.Sum, S(StatsEnumerated.MeleeAttack) + w.AttackMod, S(StatsEnumerated.MeleeDefence) + (w.CanBlock ? w.DefenceMod : 0)));
            }
        }
        if (animal && AnimalData.From(r) is { WeaponId: { } claw } a0 && db.Find(claw) is { } bite)
        {
            // A beast's teeth are a weapon record, used with martial arts.
            var maker = a0.WeaponLevelId is { } m && db.Find(m) is { } mr ? WeaponManufacturer.From(mr) : null;
            var w = WeaponData.From(bite); var made = WeaponInstance.Create(Math.Clamp(a0.AnimalStrength / 100f, .05f, 1), w, maker, null, _c);
            arms.Add((1, DamageFormulas.Packet(ma, dex, str, made, TargetKind.Human, null, 1, _c).Sum, ma + w.AttackMod, S(StatsEnumerated.MeleeDefence)));
        }
        bool fists = arms.Count == 0;
        if (fists)
        {
            var (cut, blunt) = DamageFormulas.Unarmed(ma, tough, str, _c);
            arms.Add((1, cut + blunt, ma, S(StatsEnumerated.Dodge)));
        }
        double all = arms.Sum(a => a.Share), hurt = 0, open = 0;
        foreach (var a in arms)
        {
            hurt += a.Share / all * a.Hurt * (1 - DefenceFormulas.BlockChance(FoeSkill, (float)a.Hit, _c) / 100);
            open += a.Share / all * (1 - DefenceFormulas.BlockChance((float)a.Block, FoeSkill, _c) / 100);
        }

        // The body: its race's health, how far below nothing it goes before it drops, and what the armour lets through.
        float hp = 100, through = 1;
        if (r.GetReferences("race").Select(x => db.Find(x.TargetStringId)).FirstOrDefault(x => x is not null) is { } race)
        {
            var body = RaceData.From(race, db);
            double hits = body.Anatomy.Sum(a => (double)a.HitWeight);
            if (hits > 0)
            {
                hp = (float)(body.Anatomy.Sum(a => a.HitWeight * (double)a.BaseHp) / hits);
                if (!animal) through = (float)(body.Anatomy.Sum(a => a.HitWeight * Through(r, a.Part.StringId)) / hits);
            }
        }
        if (AnimalData.From(r) is { } beast) hp *= beast.HpMult * beast.Scale(1);
        return new Worth(hurt, (hp + tough) / (open * through), fists, animal);
    }

    /// <summary>The makers a fighter's weapon can come from, with the quality of their blades.</summary>
    IEnumerable<(double Share, float Quality, WeaponManufacturer Maker)> Makers(GameRecord r)
    {
        var levels = r.GetReferences("weapon level").Select(x => (Rec: db.Find(x.TargetStringId), Share: x.Values.Value0 == 0 ? 100 : x.Values.Value0)).Where(x => x.Rec is not null).ToList();
        if (levels.Count == 0 && db.Find("917-gamedata.base") is { } plain) levels.Add((plain, 100));
        foreach (var (rec, share) in levels)
        {
            var models = rec!.GetReferences("weapon models");
            yield return (share, (models.Count == 0 ? 30 : (float)models.Average(m => m.Values.Value0)) / 100, WeaponManufacturer.From(rec));
        }
        if (levels.Count == 0) yield return (100, .2f, WeaponManufacturer.Neutral);
    }

    /// <summary>The share of a blow to one part of the body that the clothes let through.</summary>
    double Through(GameRecord r, string part)
    {
        float quality = ArmourPiece.QualityOfGrade(r.GetInt("armour grade", 1)); double left = 1;
        var worn = r.GetReferences("clothing").Where(x => x.Values.Value0 != 0 && x.Values.Value1 > 0).Select(x => (Ref: x, Item: db.Find(x.TargetStringId)))
            .Where(x => x.Item is { Type: FcsRecordType.Armour }).GroupBy(x => x.Item!.GetInt("slot"));
        foreach (var slot in worn)
        {
            double chances = slot.Sum(x => (double)x.Ref.Values.Value1), stops = 0;
            foreach (var (link, item) in slot)
            {
                if (link.Values.Value0 < 1) continue;
                var a = ArmourData.From(item!); var p = ArmourPiece.Create(a, quality);
                stops += link.Values.Value1 / chances * a.CoverageOf(part) / 100.0 * (p.CutDefence + p.BluntDefence) / 2;
            }
            left *= 1 - Math.Clamp(stops, 0, .9);
        }
        return Math.Max(.1, left);
    }

    /// <summary>How hard a raid is at its own size, with or without its named leaders. Only good for comparing.</summary>
    public double Hardness(Choice raid, bool leaders)
    {
        double mean = Makeup(raid).Sum(m => m.Share * Rules.Weight(m.Worth.Hurt, m.Worth.Holds)); int n = Math.Max(1, raid.Size);
        if (leaders || raid.Kind == Kind.Boss)
        {
            // They come in the place of the first of the others.
            var led = raid.Leaders.Take(n).Select(Of).OfType<Worth>().Select(w => Rules.Weight(w.Hurt, w.Holds)).ToList();
            mean = (mean * (n - led.Count) + led.Sum()) / n;
        }
        return Rules.Hardness(n, mean);
    }

    /// <summary>The raids from the easiest to the hardest.</summary>
    public List<Choice> Order(IEnumerable<Choice> raids, bool leaders) =>
        [.. raids.Select(r => (Raid: r, Hard: Hardness(r, leaders))).OrderBy(r => r.Hard).ThenBy(r => r.Raid.Id, StringComparer.Ordinal).Select(r => r.Raid)];

    /// <summary>Who comes in a raid, by share.</summary>
    public List<(double Share, string Id, string Name, Worth Worth)> Makeup(Choice army)
    {
        var who = new Dictionary<string, double>(StringComparer.Ordinal);
        var squads = army.Squads.Select(q => Members(q.Template)).ToList();
        int[] weights = [.. army.Squads.Select(q => q.Weight)], sent = new int[weights.Length];
        // The same squads in the same order as they are sent, so a champion who only comes with the tenth squad doesn't count in a raid of eight.
        // A boss who lives alone has no squads.
        double left = squads.Count == 0 ? 0 : army.Size;
        for (int n = 0; left > .01 && n < 400; n++)
        {
            int k = Rules.NextSquad(weights, sent); sent[k]++;
            double size = squads[k].Sum(m => m.Count), part = size > left ? left / size : 1;
            foreach (var (id, count) in squads[k]) who[id] = who.GetValueOrDefault(id) + count * part;
            left -= size * part;
        }
        double all = who.Values.Sum();
        return [.. who.Where(p => Of(p.Key) is not null).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Value / all, p.Key, db.Find(p.Key)!.Name, Of(p.Key)!.Value))];
    }

    List<(string Id, double Count)> Members(string template)
    {
        var list = new List<(string, double)>();
        if (db.Find(template) is not { } r) return list;
        var t = SquadTemplate.From(r);
        if (t.Leader is { } l) list.Add((l.Id, 1));
        double picks = Math.Max(t.NumRandomChars, (t.NumRandomChars + t.NumRandomCharsMax) / 2.0), sum = t.ChooseFrom.Sum(c => (double)SquadFactory.PickWeight(c));
        foreach (var c in t.ChooseFrom) if (sum > 0) list.Add((c.Id, picks * SquadFactory.PickWeight(c) / sum));
        foreach (var c in t.Squad.Concat(t.Squad2).Concat(t.Animals).Concat(t.Animals2)) list.Add((c.Id, c.V1 is 0 or 100 || c.V1 < c.V0 ? c.V0 : (c.V0 + c.V1) / 2.0));
        return list;
    }
}
