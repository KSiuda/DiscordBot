using OazaBot.DiscordTransport.Interactions;
using OazaBot.Features.Library;
using OazaBot.Infrastructure;
using Xunit;

public sealed class LibraryFeatureTests
{
    private static ActionArgs Action(string name, params (string Name, object? Value)[] values) =>
        new(name, values.ToDictionary(value => value.Name, value => value.Value));

    [Fact]
    public async Task PrivateEntriesCannotBeReadChangedOrRemovedByAnotherOwner()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            var repository = new LibraryRepository(store);
            var feature = new LibraryFeature(store, repository);
            await feature.ExecuteAsync(Action("dodaj", ("tytul", "Private book"), ("autor", "Author")), 7);
            var entry = Assert.Single(await repository.ReadAsync(7, d => d.Books));

            Assert.DoesNotContain("Private book", await feature.ExecuteAsync(Action("lista"), 8));
            Assert.Equal("Nie znaleziono.", await feature.ExecuteAsync(Action("szczegoly", ("id", entry.Id)), 8));
            Assert.Equal("Nie znaleziono.", await feature.ExecuteAsync(Action("ocena", ("id", entry.Id), ("ocena", 9)), 8));
            Assert.Equal("Nie znaleziono.", await feature.ExecuteAsync(Action("usun", ("id", entry.Id)), 8));
            Assert.Equal(entry, await repository.GetAsync(7, entry.Id));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ProgressCompletionAndRatingFeedOwnerStatistics()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            var repository = new LibraryRepository(store);
            var feature = new LibraryFeature(store, repository);
            await feature.ExecuteAsync(Action("dodaj", ("tytul", "Book"), ("autor", "Author"), ("strony", 100), ("status", "czytana")), 7);
            var entry = Assert.Single(await repository.ReadAsync(7, d => d.Books));
            await feature.ExecuteAsync(Action("postep", ("id", entry.Id), ("strony", 100)), 7);
            await feature.ExecuteAsync(Action("ocena", ("id", entry.Id), ("ocena", 9), ("notatka", "  Note  ")), 7);
            var completed = Assert.Single(await repository.ReadAsync(7, d => d.Books));

            Assert.Equal("przeczytana", completed.Status);
            Assert.Equal(100, completed.Progress);
            Assert.Equal(9, completed.Rating);
            Assert.Equal("Note", completed.Note);
            await feature.ExecuteAsync(Action("cel", ("rok", completed.Finished.Year), ("ksiazki", 4)), 7);
            var stats = await feature.ExecuteAsync(Action("statystyki", ("rok", completed.Finished.Year)), 7);
            Assert.Contains("1 książek, 100 stron", stats);
            Assert.Contains("Cel: 1/4 (25%)", stats);
            Assert.DoesNotContain("Cel:", await feature.ExecuteAsync(Action("statystyki", ("rok", completed.Finished.Year)), 8));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
