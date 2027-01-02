using Meitou.Modding;

namespace PickAFight;

/// <summary>What the owner of a clans server decides for everyone on it (nowhere else does it change anything), and what the player has seen and kept.</summary>
public sealed class Settings
{
    const string Off = "Off", OwnBase = "Own base only", Everything = "Everything";

    [Setting("Fights on a clans server", Hint = "Off, raids on the caller's own base only, or everything. Set by the server's owner. Single player and co-op always have everything.",
        Options = [Off, OwnBase, Everything], Server = true)]
    public string ClansFights { get; set; } = OwnBase;

    [Setting("Most fighters on a side on a clans server", Hint = "Bigger armies are cut down to this. Set by the server's owner.", Min = 10, Max = Rules.MostFighters, Step = 10, Server = true)]
    public int ClansMost { get; set; } = 200;

    /// <summary>The version whose What's new window this player closed. The game keeps it with the settings and never shows it.</summary>
    [Setting("What's new seen at", VisibleWhen = nameof(Hidden))]
    public string SeenVersion { get; set; } = "";
    /// <summary>The fights this player keeps, see <see cref="SavedFights"/>.</summary>
    [Setting("Saved fights", MaxLength = PickAFight.SavedFights.Longest, VisibleWhen = nameof(Hidden))]
    public string SavedFights { get; set; } = "";
    public bool Hidden => false;

    public Rules.Clans Where => ClansFights switch { Off => Rules.Clans.Off, Everything => Rules.Clans.Everything, _ => Rules.Clans.OwnBase };
}
