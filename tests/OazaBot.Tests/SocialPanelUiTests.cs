using Discord;
using OazaBot.DiscordTransport.Components;
using Xunit;

public sealed class SocialPanelUiTests
{
    [Fact]
    public void NavigationPreservesOwnerScopedRoutesAndSeparateRow()
    {
        var builder = SocialPanelUi.Back(42, "common.0")
            .WithButton("Details", SocialPanelUi.Id(42, "commonpage.7.0"), row: 0);
        var rows = PanelRows.Build(builder).Components.Cast<ActionRowComponent>().ToArray();

        Assert.Equal(2, rows.Length);
        Assert.Equal("social:42:commonpage.7.0", Assert.IsType<ButtonComponent>(Assert.Single(rows[0].Components)).CustomId);
        Assert.Equal(new[] { "social:42:common.0", "panel:42:nav:home", "social:42:close" },
            rows[1].Components.Cast<ButtonComponent>().Select(x => x.CustomId));
    }

    [Fact]
    public void CardPreservesMultilineBodyAndClipsWithoutSplittingSurrogatePair()
    {
        var title = new string('a', 249) + "📚";
        var body = "First\n" + new string('b', 3993) + "📚";
        var card = SocialPanelUi.Card(title, body);

        Assert.Equal(new string('a', 249), card.Title);
        Assert.Equal("First\n" + new string('b', 3993), card.Description);
        Assert.Equal("Oaza Czytelników • panel prywatny", card.Footer!.Value.Text);
    }

    [Fact]
    public void SharedTextFormattingKeepsEscapingAndSingleLineLabels()
    {
        Assert.Equal("A B C", DiscordText.Clip("A\nB\rC", 100));
        Assert.Equal("08.12.2026", DiscordText.Day(new DateOnly(2026, 12, 8)));
        Assert.Equal(@"\*title\* \_author\_ ‹@42› \[link\]", DiscordText.Safe("*title* _author_ <@42> [link]"));
    }
}
