namespace PickAFight;

/// <summary>The sums, with nothing of the engine in them.</summary>
public static class Rules
{
    public const int MostFighters = 2000;
    /// <summary>More than this on a side asks twice.</summary>
    public const int Huge = 1000;

    // Fitted to a batch of fights between raids on the bench: see docs/BENCH.md.
    const double Numbers = 0.77, Hurting = 0.62, Holding = 0.85;

    /// <summary>What one fighter adds to an army, from the hurt it does and the hurt it takes.</summary>
    public static double Weight(double hurt, double holds) => Math.Pow(Math.Max(hurt, .01), Hurting) * Math.Pow(Math.Max(holds, 1), Holding);

    /// <summary>How hard an army is, from its size and its fighters' average weight.</summary>
    public static double Hardness(int people, double weight) => Math.Pow(people, Numbers) * weight;

    /// <summary>Which squad comes next: the one furthest behind its share. The same order every time, so a rematch is the same fight.</summary>
    public static int NextSquad(IReadOnlyList<int> weights, IReadOnlyList<int> sent)
    {
        long total = weights.Sum(w => (long)w), all = sent.Sum(s => (long)s) + 1;
        int best = 0; double most = double.MinValue;
        for (int i = 0; i < weights.Count; i++)
        {
            double behind = (double)weights[i] / total * all - sent[i];
            if (behind > most + 1e-9) (best, most) = (i, behind);
        }
        return best;
    }

    /// <summary>How good a target is: near, and not already mobbed.</summary>
    public static float TargetScore(float distanceSquared, int attackers) => distanceSquared * (1 + attackers / 5) * (1 + attackers / 5);

    /// <summary>Out of the fight for this long before the fight is over, as the knocked out get up again.</summary>
    public const int QuietTicks = 150;

    /// <summary>
    /// How long a side has been out of the fight, looked at again. Someone who just came round only holds the count: people beaten earlier wake up and
    /// go down again within a blink, over and over, and the fight would go on for minutes. Once they keep their feet it starts from nothing.
    /// </summary>
    public static int Quiet(int soFar, int look, bool anybody, bool steady) => !anybody ? soFar + look : steady ? 0 : soFar;

    /// <summary>Whoever came round is back in the fight after this long on their feet.</summary>
    public const int SteadyTicks = 150;

    /// <summary>How long an army can be off the land before the fight is called off: a minute.</summary>
    public const int GoneTicks = 1800;

    /// <summary>How long a fight can go without a blow before it is called off: three minutes.</summary>
    public const int CalmTicks = 5400;

    /// <summary>Who won a fight that was called off: the side with the bigger part of it standing. Nobody, when nobody went down.</summary>
    public static Verdict Ahead(int upA, int allA, int upB, int allB) =>
        ((long)upA * allB).CompareTo((long)upB * allA) switch { > 0 => Verdict.A, < 0 => Verdict.B, _ => Verdict.Draw };

    /// <summary>What the owner of a clans server allows.</summary>
    public enum Clans { Off, OwnBase, Everything }

    /// <summary>On a clans server there is one fight at a time. Once its clan has been away this long, it is cleaned up for the next: three minutes.</summary>
    public const int AwayTicks = 5400;

    /// <summary>The same for a fight that is over, clan there or not: five minutes.</summary>
    public const int OverTicks = 9000;

    /// <summary>Why a clan can't have the fight it asks for, or null when it can.</summary>
    public static string? Refusal(Clans allowed, bool atBase, bool two) => allowed switch
    {
        Clans.Off => "The owner of this server has fights turned off.",
        Clans.OwnBase when !atBase || two => "The owner of this server allows raids on your own base only.",
        _ => null,
    };

    public enum Verdict { None, A, B, Draw }

    /// <summary>A side has lost once nobody of it stood for a while. Side A is only counted once it is all there.</summary>
    public static Verdict Judge(int quietA, int quietB) =>
        (quietA >= QuietTicks, quietB >= QuietTicks) switch { (true, true) => Verdict.Draw, (true, false) => Verdict.B, (false, true) => Verdict.A, _ => Verdict.None };

    /// <summary>North is -Z, east is +X.</summary>
    public static (float X, float Z) Side(int side) => side switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };
    public static readonly string[] Sides = ["North", "East", "South", "West"];
}

/// <summary>Every raid in turn. Kept in the save, apart from the fight that is on.</summary>
public sealed class Gauntlet
{
    /// <summary>The raids' ids in the order they come, fixed at the start so that a changed mod list doesn't shuffle it.</summary>
    public List<string> Queue { get; set; } = [];
    public int Round { get; set; }
    public int Won { get; set; }
    public int Lost { get; set; }
    public int Skipped { get; set; }
    public bool AtBase { get; set; }
    public int Side { get; set; }
    public double Seconds { get; set; }

    public bool Done => Round >= Queue.Count;
    public string? Next => Done ? null : Queue[Round];

    /// <summary>A round is over. Only a win goes on: after a loss or a draw the same raid comes again.</summary>
    public void Over(bool won, double seconds)
    {
        if (Done) return;
        Seconds += seconds;
        if (won) { Won++; Round++; } else Lost++;
    }

    public void Skip() { if (!Done) { Skipped++; Round++; } }
}
