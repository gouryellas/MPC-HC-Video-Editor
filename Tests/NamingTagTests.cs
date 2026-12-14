using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

/// <summary>
/// That a name carries the tags it should, in the order it should.
/// </summary>
/// <remarks>
/// Every tag is a switch and a name carries whichever are on. The order
/// is the one the Manage tags window lists, which is the order of
/// <see cref="AppSettings.Suffixes"/> — not the order the tags were
/// switched on in. Somebody who drags a tag up that list expects every
/// filename after to follow it.
/// </remarks>
public class NamingTagTests
{
    private static AppSettings Tagged(params string[] names)
    {
        var settings = new AppSettings();
        foreach (var name in names) settings.Suffixes.Add(new SuffixEntry(name));
        return settings;
    }

    [Fact]
    public void An_older_settings_file_keeps_the_tag_it_was_using()
    {
        // Written before tags were switches: one name in the old field and
        // nothing in the set. It is the tag that is on, with no migration
        // to run and nothing lost by reading the file in either version.
        var settings = Tagged("alpha", "beta");
        settings.ActiveSuffixText = "beta";

        Assert.Equal(new[] { "beta" }, settings.ResolveActiveSuffixTexts());
    }

    [Fact]
    public void Several_tags_are_listed_in_manage_tags_order()
    {
        var settings = Tagged("alpha", "beta", "gamma");

        // Switched on back to front, which must not decide the order.
        settings.ActiveSuffixTexts.Add("gamma");
        settings.ActiveSuffixTexts.Add("alpha");

        Assert.Equal(new[] { "alpha", "gamma" }, settings.ResolveActiveSuffixTexts());
    }

    [Fact]
    public void A_tag_that_is_gone_is_not_written()
    {
        // Removed from the list while it was switched on. The set is read
        // against the list rather than trusted on its own.
        var settings = Tagged("alpha");
        settings.ActiveSuffixTexts.Add("deleted");

        Assert.Empty(settings.ResolveActiveSuffixTexts());
    }

    [Fact]
    public void The_last_tag_can_be_switched_off()
    {
        // An empty set is also what an older file looks like, and that is
        // read as "use the tag recorded in the old field" — so the last
        // tag going off has to say so with the flag, or it comes back.
        var settings = Tagged("alpha");
        settings.ActiveSuffixText = "alpha";
        settings.ActiveSuffixTexts.Add("alpha");

        // What SettingsService.ToggleSuffix does taking the last one off.
        settings.ActiveSuffixTexts.Clear();
        settings.UseNamingTag = false;

        Assert.Empty(settings.ResolveActiveSuffixTexts());
    }

    [Fact]
    public void No_tag_at_all_beats_every_switch()
    {
        var settings = Tagged("alpha", "beta");
        settings.ActiveSuffixTexts.Add("alpha");
        settings.UseNamingTag = false;

        Assert.Empty(settings.ResolveActiveSuffixTexts());
    }
}
