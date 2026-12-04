using Discord;
using OazaBot.Infrastructure;
using Xunit;

public sealed class PanelRowsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LibraryPanelKeepsNavigationSeparate(bool hasBooks)
    {
        var b=PanelRows.Create().WithButton("Wstecz","back",row:4).WithButton("Menu","home",row:4).WithButton("Zamknij","close",row:4);
        b.WithSelectMenu(new SelectMenuBuilder().WithCustomId("shelf").AddOption("Wszystkie","all"),row:0);
        if(hasBooks)b.WithSelectMenu(new SelectMenuBuilder().WithCustomId("book").AddOption("Książka","1"),row:1);
        b.WithButton("Poprzednia","prev",row:2).WithButton("Następna","next",row:2).WithButton("Szukaj","search",row:3);
        var rows=PanelRows.Build(b).Components.Cast<ActionRowComponent>().ToArray();
        Assert.Equal(hasBooks?5:4,rows.Length);
        Assert.IsType<SelectMenuComponent>(Assert.Single(rows[0].Components));
        Assert.Equal(3,rows[^1].Components.Count);
        Assert.All(rows[^1].Components,x=>Assert.IsType<ButtonComponent>(x));
    }
    [Fact]
    public void SparsePanelDoesNotSendEmptyRows()
    {
        var b=PanelRows.Create().WithButton("Zamknij","close",row:4);
        Assert.Single(PanelRows.Build(b).Components);
    }
}
