namespace PickAFight.Tests;

/// <summary>The player's saved fights: kept as one line of text with their settings, and read back from whatever is there.</summary>
public sealed class SavedFightsTests
{
    static readonly SavedFight Raid = new("51-Dialogue (10).mod", 100, true, 2), Armies = new("7-gamedata.base", 0, false, 1, "9-My, mod; v2.mod", 2000, true);

    [Fact]
    public void They_come_back_as_they_were()
    {
        Assert.Equal([Raid, Armies], SavedFights.Read(SavedFights.Write([Raid, Armies])));
        Assert.Empty(SavedFights.Read(""));
        Assert.Equal("", SavedFights.Write([]));
    }

    [Fact]
    public void The_newest_comes_first_and_the_same_one_is_kept_once()
    {
        Assert.Equal([Armies, Raid], SavedFights.With([Raid], Armies));
        Assert.Equal([Armies, Raid], SavedFights.With([Armies, Raid], Raid));
        Assert.Equal([Raid], SavedFights.Read(SavedFights.Write([Raid, Raid])));
    }

    [Fact]
    public void Broken_entries_are_left_out()
    {
        string good = SavedFights.Write([Raid]);
        foreach (string bad in (string[])["nonsense", "|1|0|0||0|0", "a|-1|0|0||0|0", "a|2001|0|0||0|0", "a|1|0|4||0|0", "a|1|0|x||0|0", "a|1|0|0||99999999999|0", "a|1|0|0||0"])
            Assert.Equal([Raid], SavedFights.Read($"{bad}/{good}"));
    }

    [Fact]
    public void A_full_list_takes_no_more()
    {
        List<SavedFight> all = [];
        for (int i = 0; i < SavedFights.Most; i++) all = SavedFights.With(all, Raid with { Army = $"{i}-gamedata.base" })!;
        Assert.Null(SavedFights.With(all, Raid));
        Assert.NotNull(SavedFights.With(all, all[3]));
        // And none that the game would cut short.
        Assert.Null(SavedFights.With([Raid with { Army = new('a', SavedFights.Longest - 20) }], Armies));
    }

    /// <summary>The game cuts a setting's text at its MaxLength, which would lose the last fights.</summary>
    [Fact]
    public void The_setting_holds_the_longest_list()
    {
        var about = (Meitou.Modding.SettingAttribute)Attribute.GetCustomAttribute(typeof(Settings).GetProperty(nameof(Settings.SavedFights))!, typeof(Meitou.Modding.SettingAttribute))!;
        Assert.Equal(SavedFights.Longest, about.MaxLength);
        Assert.False(about.Server);
    }
}
