using System.Globalization;

namespace PickAFight;

/// <summary>A fight the player keeps, to start again with one click. People 0: the army's own size. An empty Army2: against you, not another army.</summary>
public sealed record SavedFight(string Army, int People, bool AtBase, int Side, string Army2 = "", int People2 = 0, bool Join = false);

/// <summary>
/// The kept fights as one line of text, which is how the game keeps them with the player's settings: on their own PC, for every save and server.
/// Armies go by their record ids, so a fight of a mod that is off is still there when the mod is back.
/// </summary>
public static class SavedFights
{
    /// <summary>The most a list holds, and the longest text the game keeps for a setting.</summary>
    public const int Most = 24, Longest = 4096;
    // Record ids end in a file name, and no file name on Windows has either of these in it.
    const char Between = '/', Within = '|';

    public static List<SavedFight> Read(string text)
    {
        var all = new List<SavedFight>();
        foreach (string one in text.Split(Between, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = one.Split(Within);
            if (f.Length != 7 || f[0].Length == 0 || !Number(f[1], Rules.MostFighters, out int people) || !Number(f[3], 3, out int side) || !Number(f[5], Rules.MostFighters, out int people2)) continue;
            var fight = new SavedFight(f[0], people, f[2] == "1", side, f[4], people2, f[6] == "1");
            if (all.Count < Most && !all.Contains(fight)) all.Add(fight);
        }
        return all;
    }

    static bool Number(string text, int most, out int n) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n <= most;

    public static string Write(IEnumerable<SavedFight> all) => string.Join(Between, all.Select(f => string.Join(Within,
        f.Army, f.People.ToString(CultureInfo.InvariantCulture), f.AtBase ? "1" : "0", f.Side.ToString(CultureInfo.InvariantCulture), f.Army2, f.People2.ToString(CultureInfo.InvariantCulture), f.Join ? "1" : "0")));

    /// <summary>The list with one more, the newest first. Null when there is no room for it.</summary>
    public static List<SavedFight>? With(IReadOnlyList<SavedFight> all, SavedFight fight)
    {
        if (all.Contains(fight)) return [.. all];
        List<SavedFight> more = [fight, .. all];
        return more.Count <= Most && Write(more).Length <= Longest ? more : null;
    }
}
