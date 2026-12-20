using WinScreen.Updates;
using Xunit;

namespace WinScreen.Tests;

/// <summary>What's new (11.8 part 1): offered once per release after an update, never on a first install or a local build.</summary>
public sealed class WhatsNewTests
{
    [Theory]
    [InlineData("1.0.0", "1.1.0", true)] // An update.
    [InlineData(null, "1.1.0", true)] // Settings from before the list kept no version: they come from an update.
    [InlineData("1.1.0-beta", "1.1.0", false)] // Already offered for this release's beta.
    [InlineData("1.1.0", "1.1.0", false)]
    [InlineData("1.7.1", "1.7.0", false)] // An older copy, run after a newer one.
    public void It_is_offered_once_per_release_after_an_update(string? lastSeen, string current, bool offered) =>
        Assert.Equal(offered, WhatsNew.ShouldOffer(current, lastSeen, firstRun: false, published: true));

    [Fact]
    public void Not_on_a_first_install_nor_for_a_local_build_nor_without_a_list()
    {
        Assert.False(WhatsNew.ShouldOffer("1.1.0", null, firstRun: true, published: true));
        Assert.False(WhatsNew.ShouldOffer("1.1.0", "1.0.0", firstRun: false, published: false));
        Assert.False(WhatsNew.ShouldOffer("0.1.0", null, firstRun: false, published: true));
    }

    [Fact]
    public void A_local_build_leaves_the_published_release_its_offer()
    {
        // The owner runs local betas of 1.1.0, then the published 1.1.0 arrives.
        string? lastSeen = WhatsNew.Remember("1.1.0-beta.11", null, published: false);
        Assert.Null(lastSeen);
        Assert.True(WhatsNew.ShouldOffer("1.1.0", lastSeen, firstRun: false, published: true));
        Assert.Equal("1.1.0", WhatsNew.Remember("1.1.0", lastSeen, published: true));
        Assert.Equal("1.0.0", WhatsNew.Remember("1.1.0-beta.11", "1.0.0", published: false));
    }

    // Owner, 20 Dec 2026: someone with the installed 1.7.1 and an older portable copy was told, with New versions off,
    // that WinScreen had been updated to 1.7.0. The two copies share the settings, and each start of the other one
    // counted as an update.
    [Fact]
    public void An_older_copy_beside_a_newer_one_is_never_offered_and_never_recorded()
    {
        string? lastSeen = WhatsNew.Remember("1.7.1", "1.7.0", published: true);
        Assert.Equal("1.7.1", lastSeen);

        Assert.False(WhatsNew.ShouldOffer("1.7.0", lastSeen, firstRun: false, published: true));
        lastSeen = WhatsNew.Remember("1.7.0", lastSeen, published: true);
        Assert.Equal("1.7.1", lastSeen);

        Assert.False(WhatsNew.ShouldOffer("1.7.1", lastSeen, firstRun: false, published: true));
        Assert.True(WhatsNew.ShouldOffer("1.8.0", lastSeen, firstRun: false, published: true));
        Assert.Equal("1.8.0", WhatsNew.Remember("1.8.0", lastSeen, published: true));

        // Compared as versions, not as text.
        Assert.Equal("1.10.0", WhatsNew.Remember("1.9.0", "1.10.0", published: true));
        Assert.Equal("1.10.0", WhatsNew.Remember("1.10.0", "1.9.0", published: true));
    }

    // From 1.6.0 the list has groups (owner, 8 Dec: new features apart from bug fixes): a "# " line heads one.
    [Fact]
    public void Group_headings_stand_alone_and_points_have_bullets()
    {
        Assert.Equal(string.Join(Environment.NewLine, "New features", "• A", "", "Bug fixes", "• B"),
            WhatsNew.Text(["# New features", "A", "# Bug fixes", "B"]));
        Assert.Equal("• A", WhatsNew.Text(["A"]));
    }

    [Theory]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void The_1_6_0_list_has_its_groups_in_the_same_places_in_every_language(string language)
    {
        string[] english = WhatsNew.For("1.6.0", "en")!, lines = WhatsNew.For("1.6.0", language)!;
        Assert.Equal(english.Length, lines.Length);
        Assert.Equal(english.Select(line => line.StartsWith("# ")), lines.Select(line => line.StartsWith("# ")));
        Assert.Matches(@"^\d+ other fixes\.$", english[^1]);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void Every_list_is_in_every_language_with_the_same_number_of_lines(string language)
    {
        string[] english = WhatsNew.For("1.1.0", "en")!;
        string[] lines = WhatsNew.For("1.1.0-beta.11", language)!;
        Assert.NotEmpty(english);
        Assert.Equal(english.Length, lines.Length);
        Assert.All(lines, line => Assert.False(string.IsNullOrWhiteSpace(line)));
    }
}
