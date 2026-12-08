using OazaBot.Infrastructure;
using Xunit;
using System.Text;
using System.Xml.Linq;
using OazaBot.Features.Bingo;

public sealed class BingoV2Tests
{
    private static readonly DateOnly Today = new(2026, 12, 5);
    [Fact]
    public void TemplatesProduceValidUniqueBoardsAndRequireOptIn()
    {
        var d = new CommunityData();
        var template = BingoV2Rules.Template("fantasy");
        Assert.Throws<ArgumentException>(() => BingoV2Rules.Create(d, "Board", template.Categories, Today, Today.AddDays(30), "night", Today));
        d.Integrations.Club = d.Integrations.Club.Set(ClubOption.AdvancedBingo, "1");
        foreach (var t in BingoV2Rules.Templates.Where(x => x.Key != "custom"))
        {
            var id = BingoV2Rules.Create(d, t.Name, t.Categories, Today, Today.AddDays(30), "night", Today);
            var b = SocialRules.Board(d.Social, id);
            Assert.Contains(b.Categories.Length, new[] { 9, 25 });
            Assert.Equal(b.Categories.Length, b.Categories.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal("night", b.Theme);
        }
        Assert.Throws<ArgumentException>(() => BingoV2Rules.Create(d, "Board", template.Categories, Today, Today.AddDays(30), "invalid", Today));
        Assert.Equal("optevents", OptionSections.RouteFor(ClubOption.AdvancedBingo));
    }
    [Fact]
    public void AvailableBooksAreOwnerScopedAndExcludeFutureAndOtherCells()
    {
        var board = new BingoBoard(1, "Board", BingoV2Rules.Template("general").Categories.Split('\n'), Today.AddDays(-4), Today.AddDays(10));
        Book Make(int id, ulong owner, string title, int day) => new(id, owner, title, "Author", 100, new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero), "przeczytana");
        Book[] books = [Make(1, 1, "Used", 2), Make(2, 1, "Other", 3), Make(3, 2, "Private", 3), Make(4, 1, "Future", 6), Make(5, 1, "Used", 4)];
        BingoEntry[] entries = [new(1, 1, 0, 1, "Used", "Author", null)];
        Assert.Equal(new[] { 2 }, BingoV2Rules.AvailableBooks(board, 1, 1, books, entries, Today).Select(x => x.Id));
        Assert.Equal(new[] { 1, 2, 5 }, BingoV2Rules.AvailableBooks(board, 1, 0, books, entries, Today).Select(x => x.Id));
        Assert.Empty(BingoV2Rules.AvailableBooks(board with
        {
            Closed = true
        }, 1, 0, books, entries, Today));
    }
    [Fact]
    public void GraphicPalettesPreserveSafeSvgAndDates()
    {
        var board = new BingoBoard(1, "Board <test>", BingoV2Rules.Template("general").Categories.Split('\n'), Today, Today.AddDays(30), Theme: "paper");
        var entries = new[] { new BingoEntry(1, 1, 0, 1, "<script>alert(1)</script>", "Author", null) };
        var xml = XDocument.Parse(Encoding.UTF8.GetString(BingoGraphic.Render(board, entries)));
        Assert.Contains("05.12.2026", xml.Root!.Value);
        Assert.DoesNotContain(xml.Descendants(), x => x.Name.LocalName == "script");
        Assert.Contains(xml.Descendants(), x => (string?)x.Attribute("fill") == BingoV2Rules.Palette("paper").Background);
        Assert.StartsWith("🟩", BingoV2Rules.Grid(board, entries));
        Assert.Equal(Feature.Bingo, FeatureAccessService.SocialAction(["boardadvanced"]));
    }
}
