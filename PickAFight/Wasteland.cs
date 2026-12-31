using System.Reflection;

namespace PickAFight;

/// <summary>
/// The Wasteland Remembers, when it is there. It turns people who got away from your squad into rivals who come back for months. An army that is gone
/// after the fight must not leave any, so its people are named to that mod's public LeaveAlone.
/// </summary>
static class Wasteland
{
    static readonly HashSet<(string, string)> Told = [];
    static MethodInfo? s_call; static bool s_looked;

    /// <summary>Told once a fight, as another game may have been loaded since the last one.</summary>
    public static void Forget() => Told.Clear();

    public static void LeaveAlone(string name, string army)
    {
        if (name.Length == 0 || !Told.Add((name, army))) return;
        try
        {
            if (!s_looked)
            {
                s_looked = true;
                s_call = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LivingWastelandMeitou")?.GetType("LivingWasteland.MeitouMod.WastelandApi", false)
                    ?.GetMethod("LeaveAlone", BindingFlags.Public | BindingFlags.Static, null, [typeof(string), typeof(string), typeof(string)], null);
                if (s_call is not null) Mod.Log("The Wasteland Remembers is here: nobody in our armies becomes a rival");
            }
            s_call?.Invoke(null, [name, army, "Pick a Fight"]);
        }
        catch (Exception e) { s_call = null; Mod.Log($"The Wasteland Remembers did not take a name: {e.GetBaseException().Message}"); }
    }
}
