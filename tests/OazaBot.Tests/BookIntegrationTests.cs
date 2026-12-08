using System.Text;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.Library.Import;

public sealed class BookIntegrationTests
{
    [Theory]
    [InlineData("0-306-40615-2", "9780306406157")]
    [InlineData("9780306406157", "9780306406157")]
    [InlineData("9780306406158", null)]
    [InlineData("invalid", null)]
    public void NormalizesAndValidatesIsbn(string input, string? expected) => Assert.Equal(expected, BookIdentity.Isbn(input));

    [Fact]
    public void ImportSupportsQuotedFieldsAndMissingCompletionDates()
    {
        const string csv = "Book Id,Title,Author,ISBN13,My Rating,Number of Pages,Date Read,Exclusive Shelf\r\n" +
            "42,\"Title, with comma\",Author,9780306406157,4,320,2025/10/01,read\r\n" +
            "43,Another,Author,,0,0,,currently-reading\r\n" +
            "44,Unknown date,Author,,5,100,,read\r\n" +
            "45,Other,Author,,0,1,,unknown\r\n";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var batch = GoodreadsCsv.Parse(stream, 123);
        Assert.Equal(3, batch.Books.Count);
        Assert.Equal(1, batch.Skipped);
        Assert.Equal("Title, with comma", batch.Books[0].Title);
        Assert.Equal(8, batch.Books[0].Rating);
        Assert.Equal(4, batch.Books[0].OriginalRating);
        Assert.Equal(320, batch.Books[0].Progress);
        Assert.Equal("czytana", batch.Books[1].Status);
        Assert.Equal(DateTimeOffset.MinValue, batch.Books[2].Finished);
        var d = new CommunityData();
        Assert.Equal((3, 0, 0), GoodreadsCsv.Merge(d, 123, batch));
        Assert.Equal((0, 3, 0), GoodreadsCsv.Merge(d, 123, batch));
        Assert.Equal((1, 320L), CommunityRules.Stats(d, 123, 2025));
    }
    [Fact]
    public void PreviewDoesNotCommitAndImportsArePrivate()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(dir, "books.json"));
            var entry = new Book(0, 123, "Title", "Author", 200, DateTimeOffset.UtcNow, Source: "goodreads", ExternalId: "12");
            var batch = new ImportBatch([entry], 0);
            Assert.Equal((1, 0, 0), store.Read(d => GoodreadsCsv.Merge(d, 123, batch)));
            Assert.Empty(store.Read(d => d.Books));
            Assert.Throws<ArgumentException>(() => store.Change(d => GoodreadsCsv.Merge(d, 456, batch)));
            Assert.Equal((1, 0, 0), store.Change(d => GoodreadsCsv.Merge(d, 123, batch)));
            Assert.Equal((1, 0, 0), store.Change(d => GoodreadsCsv.Merge(d, 456, new ImportBatch([entry with { Owner = 456 }], 0))));
            Assert.Equal(2, store.Read(d => d.Books.Count));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
    [Fact]
    public void ExportEscapesSpreadsheetFormulaAndQuotes()
    {
        var book = new Book(1, 1, "=1+1", "Author, \"Quoted\"", 1, DateTimeOffset.MinValue);
        var csv = Encoding.UTF8.GetString(GoodreadsCsv.Export([book]));
        Assert.Contains("\"'=1+1\"", csv);
        Assert.Contains("\"Author, \"\"Quoted\"\"\"", csv);
    }
    [Fact]
    public void KnownDistinctEditionsAreNotMerged()
    {
        var first = new Book(1, 1, "Same", "Author", 200, DateTimeOffset.UtcNow, Isbn: "9780306406157");
        var second = first with
        {
            Id = 2,
            Isbn = "9780131103627"
        };
        Assert.False(BookIdentity.Same(first, second));
        Assert.True(BookIdentity.Same(first, first with
        {
            Id = 3,
            Isbn = "0306406152"
        }));
    }
    [Fact]
    public void DailyRecurrencePreservesWarsawTimeAcrossDst()
    {
        var due = new DateTimeOffset(2027, 3, 27, 9, 0, 0, TimeSpan.FromHours(1));
        var d = new CommunityData();
        CommunityRules.AddReminder(d, 1, 0, due, "test", 1440);
        var next = CommunityRules.NextReminder(d.Reminders[0], due)!;
        Assert.Equal(new DateTimeOffset(2027, 3, 28, 9, 0, 0, TimeSpan.FromHours(2)), next.Due);
    }
    [Fact]
    public void MonthlyRecurrenceRetainsOriginalDay()
    {
        var due = new DateTimeOffset(2027, 1, 31, 9, 0, 0, TimeSpan.FromHours(1));
        var d = new CommunityData();
        CommunityRules.AddReminder(d, 1, 0, due, "test", -1);
        var feb = CommunityRules.NextReminder(d.Reminders[0], due)!;
        Assert.Equal(28, feb.Due.Day);
        Assert.Equal(2, feb.Due.Month);
        var mar = CommunityRules.NextReminder(feb, feb.Due)!;
        Assert.Equal(31, mar.Due.Day);
        Assert.Equal(3, mar.Due.Month);
    }
    [Theory]
    [InlineData("https://evil.example/cover.png")]
    [InlineData("https://books.google.com.evil.example/cover.png")]
    [InlineData("https://user@books.google.com/cover.png")]
    public void RejectsUntrustedCoverHosts(string url) => Assert.Null(CatalogJson.SafeCover(url));
}
