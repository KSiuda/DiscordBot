using System.Collections.Concurrent;
using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Infrastructure;
using OazaBot.Features.Library.Import;
using OazaBot.Features.BookClub;
namespace OazaBot.Features.Library.Interactions;

public sealed class CatalogFeature(BotSettings settings, BookCatalog catalog, CommunityStore store, LibraryRepository library, IHttpClientFactory factory, ILogger<CatalogFeature> logger)
{
    private sealed record Session(ulong Owner, string Mode, CatalogBook[] Books, DateTimeOffset Expires, string? Parent = null);
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private sealed record PendingImport(ulong Owner, ImportBatch Batch, DateTimeOffset Expires);
    private readonly ConcurrentDictionary<string, PendingImport> _imports = new();
    public void InvalidateOwner(ulong owner)
    {
        foreach (var x in _sessions.Where(x => x.Value.Owner == owner))
            _sessions.TryRemove(x.Key, out _);
        foreach (var x in _imports.Where(x => x.Value.Owner == owner))
            _imports.TryRemove(x.Key, out _);
    }
    private readonly SemaphoreSlim _importSlots = new(3, 3);
    private readonly object _importGate = new();
    public static bool IsCommand(string name) => name is "szukaj-ksiazki" or "import-goodreads" or "eksport-biblioteczki";
    public static IEnumerable<SlashCommandBuilder> Commands()
    {
        yield return new SlashCommandBuilder().WithName("szukaj-ksiazki").WithDescription("Znajdź książkę w Google Books i Open Library")
            .AddOption("tytul", ApplicationCommandOptionType.String, "Tytuł, autor lub ISBN", isRequired: true)
            .AddOption("cel", ApplicationCommandOptionType.String, "biblioteczka lub klub");
        yield return new SlashCommandBuilder().WithName("import-goodreads").WithDescription("Importuj prywatny eksport Goodreads CSV")
            .AddOption("plik", ApplicationCommandOptionType.Attachment, "Plik goodreads_library_export.csv", isRequired: true);
        yield return new SlashCommandBuilder().WithName("eksport-biblioteczki").WithDescription("Pobierz własną biblioteczkę jako CSV");
    }
    private bool Authorized(SocketInteraction i) => i.GuildId == settings.GuildId && i.User is SocketGuildUser;
    private void Require(SocketInteraction i, Feature feature) => FeatureAccessService.Require(store.ReadAccess(), feature, (IGuildUser)i.User);
    private static string Id(string key, string action) => "catalog:" + key + ":" + action;
    private static string Clip(string s, int n) => BookIdentity.Clip(s, n);
    private static Embed Card(CatalogBook b)
    {
        var e = new EmbedBuilder().WithTitle(Clip(b.Title, 256)).WithUrl(b.SourceUrl).WithDescription(b.Author)
            .WithColor(new Color(0xD6A34A)).WithFooter(b.Source == "google" ? "Google Books • wydanie" : b.Source == "openlibrary-edition" ? "Open Library • wydanie" : "Open Library • dzieło")
            .AddField("Strony", b.Pages > 0 ? b.Pages.ToString() : "Nieznane", true).AddField("ISBN", b.Isbn ?? "Brak", true);
        if (b.Language is not null)
            e.AddField("Język", Clip(b.Language, 100), true);
        if (b.Publisher is not null)
            e.AddField("Wydawca", Clip(b.Publisher, 200), true);
        if (b.Year is not null)
            e.AddField("Rok", Clip(b.Year, 100), true);
        if (b.CoverUrl is not null)
            e.WithThumbnailUrl(b.CoverUrl);
        return e.Build();
    }
    public async Task HandleCommandAsync(SocketSlashCommand cmd)
    {
        try
        {
            if (!Authorized(cmd))
            {
                await cmd.RespondAsync("Brak dostępu.", ephemeral: true);
                return;
            }
            await InteractionTelemetry.ObserveAsync(cmd, cmd.DeferAsync(ephemeral: true));
            if (cmd.Data.Name == "eksport-biblioteczki")
            {
                Require(cmd, Feature.Library);
                await ExportCoreAsync(cmd);
                return;
            }
            if (cmd.Data.Name == "import-goodreads")
            {
                Require(cmd, Feature.Library);
                await ImportCoreAsync(cmd, cmd.Data.Options.Single().Value as IAttachment);
                return;
            }
            var query = cmd.Data.Options.First(x => x.Name == "tytul").Value.ToString() ?? "";
            var mode = cmd.Data.Options.FirstOrDefault(x => x.Name == "cel")?.Value.ToString()?.Trim().ToLowerInvariant() ?? "biblioteczka";
            await SearchCoreAsync(cmd, query, mode);
        }
        catch (Exception ex) { await Error(cmd, ex); }
    }
    internal Task<CatalogSearch> SearchReferenceBooksAsync(SocketInteraction interaction, string query, CancellationToken ct)
    {
        if (!Authorized(interaction))
            throw new ArgumentException("Brak dostępu.");
        Require(interaction, Feature.Library);
        return catalog.SearchAsync(query, ct);
    }

    public async Task SearchFromPanelAsync(SocketModal modal, string query, string mode)
    {
        try
        {
            if (!Authorized(modal))
                throw new ArgumentException("Brak dostępu.");
            await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync(ephemeral: true));
            await SearchCoreAsync(modal, query, mode);
        }
        catch (Exception ex) { await Error(modal, ex); }
    }
    public async Task ExportAsync(SocketMessageComponent component)
    {
        try
        {
            if (!Authorized(component))
                throw new ArgumentException("Brak dostępu.");
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync(ephemeral: true));
            Require(component, Feature.Library);
            await ExportCoreAsync(component);
        }
        catch (Exception ex) { await Error(component, ex); }
    }
    public async Task ImportFromPanelAsync(SocketModal modal)
    {
        try
        {
            if (!Authorized(modal))
                throw new ArgumentException("Brak dostępu.");
            await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync(ephemeral: true));
            Require(modal, Feature.Library);
            await ImportCoreAsync(modal, modal.Data.Attachments.SingleOrDefault());
        }
        catch (Exception ex) { await Error(modal, ex); }
    }
    private async Task ExportCoreAsync(SocketInteraction interaction)
    {
        var bytes = await library.ReadAsync(interaction.User.Id, d => GoodreadsCsv.Export(d.Books));
        using var stream = new MemoryStream(bytes);
        await interaction.FollowupWithFileAsync(stream, "oazabot-biblioteczka.csv", text: "Twój prywatny eksport.", ephemeral: true, allowedMentions: AllowedMentions.None);
    }
    private async Task ImportCoreAsync(SocketInteraction interaction, IAttachment? file)
    {
        if (!await _importSlots.WaitAsync(TimeSpan.FromSeconds(2)))
            throw new ArgumentException("Import jest chwilowo zajęty. Spróbuj ponownie.");
        try
        {
            await ImportCoreLimitedAsync(interaction, file);
        }
        finally { _importSlots.Release(); }
    }
    private async Task ImportCoreLimitedAsync(SocketInteraction interaction, IAttachment? file)
    {
        if (file is null || file.Size > GoodreadsCsv.MaxBytes || !file.Filename.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Wybierz plik CSV do 4 MB.");
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Host is not ("cdn.discordapp.com" or "media.discordapp.net") || !uri.AbsolutePath.StartsWith("/attachments/", StringComparison.Ordinal))
            throw new ArgumentException("Nieprawidłowy adres załącznika.");
        using var response = await factory.CreateClient("book-catalog").GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        using var input = await response.Content.ReadAsStreamAsync();
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
        {
            if (data.Length + count > GoodreadsCsv.MaxBytes)
                throw new ArgumentException("Plik przekracza 4 MB.");
            data.Write(buffer, 0, count);
        }
        data.Position = 0;
        var batch = GoodreadsCsv.Parse(data, interaction.User.Id);

        var preview = await library.ReadAsync(interaction.User.Id, d => GoodreadsCsv.Merge(d, interaction.User.Id, batch));
        var key = Guid.NewGuid().ToString("N");
        lock (_importGate)
        {
            foreach (var pair in _imports)
                if (pair.Value.Expires <= DateTimeOffset.UtcNow || pair.Value.Owner == interaction.User.Id)
                    _imports.TryRemove(pair.Key, out _);
            if (_imports.Count >= 16)
                throw new ArgumentException("Za dużo aktywnych importów.");
            _imports[key] = new(interaction.User.Id, batch, DateTimeOffset.UtcNow.AddMinutes(10));
        }
        var embed = new EmbedBuilder().WithTitle("Podgląd importu Goodreads").WithDescription($"Nowe książki: **{preview.Added}**\nDuplikaty: {preview.Duplicates}\nPominięte wiersze: {batch.Skipped}\nPonad limit: {preview.Limit}\n\nIstniejące wpisy nie zostaną nadpisane.").WithColor(new Color(0xD6A34A)).Build();
        await interaction.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = embed; m.Components = new ComponentBuilder().WithButton("Zatwierdź import", Id(key, "import-confirm"), ButtonStyle.Success).WithButton("Anuluj", Id(key, "import-cancel"), ButtonStyle.Secondary).Build(); });
    }
    private async Task SearchCoreAsync(SocketInteraction interaction, string query, string mode)
    {
        if (mode is not ("biblioteczka" or "klub"))
            throw new ArgumentException("Cel: biblioteczka lub klub.");
        Require(interaction, mode == "klub" ? Feature.BookClub : Feature.Library);
        var resultSearch = await catalog.SearchAsync(query);
        foreach (var pair in _sessions)
            if (pair.Value.Expires <= DateTimeOffset.UtcNow)
                _sessions.TryRemove(pair.Key, out _);
        if (resultSearch.Books.Count == 0)
        {
            await interaction.ModifyOriginalResponseAsync(m => { m.Content = "Brak wyników. " + string.Join(", ", resultSearch.Unavailable); m.Embeds = Array.Empty<Embed>(); m.Components = new ComponentBuilder().WithButton("Wstecz", $"panel:{interaction.User.Id}:nav:{(mode == "klub" ? "club" : "books")}", ButtonStyle.Secondary).WithButton("Menu główne", $"panel:{interaction.User.Id}:nav:home", ButtonStyle.Secondary).WithButton("Zamknij", $"panel:{interaction.User.Id}:close:x", ButtonStyle.Secondary).Build(); });
            return;
        }
        if (_sessions.Count >= 500)
            throw new ArgumentException("Wyszukiwarka zajęta. Spróbuj później.");
        var key = Guid.NewGuid().ToString("N");
        var books = resultSearch.Books.ToArray();
        _sessions[key] = new(interaction.User.Id, mode, books, DateTimeOffset.UtcNow.AddMinutes(10));
        await interaction.ModifyOriginalResponseAsync(m => { m.Content = "Wybierz wynik. " + (resultSearch.Unavailable.Count > 0 ? "Niedostępne: " + string.Join(", ", resultSearch.Unavailable) : ""); m.Embeds = Array.Empty<Embed>(); m.Components = Results(key, _sessions[key]); });

    }
    private static MessageComponent Results(string key, Session session)
    {
        var menu = new SelectMenuBuilder().WithCustomId(Id(key, "select")).WithPlaceholder("Wybierz książkę lub wydanie");
        for (int i = 0; i < session.Books.Length; i++)
        {
            var b = session.Books[i];
            menu.AddOption(Clip(b.Title, 100), i.ToString(), Clip($"{b.Author} • {b.Language ?? b.Source} • {b.Publisher ?? b.Year ?? "?"}", 100));
        }
        var buttons = new ComponentBuilder().WithSelectMenu(menu).WithButton("Wstecz", $"panel:{session.Owner}:nav:{(session.Mode == "klub" ? "club" : "books")}", ButtonStyle.Secondary, row: 1)
            .WithButton("Menu główne", $"panel:{session.Owner}:nav:home", ButtonStyle.Secondary, row: 1).WithButton("Zamknij", Id(key, "close"), ButtonStyle.Secondary, row: 1);
        if (session.Parent is { } parent)
            buttons.WithButton("Poprzednie wyniki", Id(parent, "results"), ButtonStyle.Secondary, row: 1);
        return buttons.Build();
    }
    public async Task HandleComponentAsync(SocketMessageComponent component)
    {
        try
        {
            var p = component.Data.CustomId.Split(':');
            if (Authorized(component) && p.Length == 3 && p[2] is "import-confirm" or "import-cancel")
            {
                if (!_imports.TryGetValue(p[1], out var pending) || pending.Owner != component.User.Id || pending.Expires <= DateTimeOffset.UtcNow)
                {
                    await component.RespondAsync("Import wygasł.", ephemeral: true);
                    return;
                }
                if (p[2] == "import-confirm")
                    Require(component, Feature.Library);
                if (!_imports.TryRemove(p[1], out _))
                {
                    await component.RespondAsync("Import został już obsłużony.", ephemeral: true);
                    return;
                }
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                var msg = "Anulowano import.";
                if (p[2] == "import-confirm")
                {
                    var count = await library.ChangeAsync(component.User.Id, d => GoodreadsCsv.Merge(d, component.User.Id, pending.Batch));
                    msg = $"Dodano {count.Added} książek. Duplikaty: {count.Duplicates}; pominięte: {pending.Batch.Skipped}; limit: {count.Limit}.";
                }
                await component.ModifyOriginalResponseAsync(m => { m.Content = msg; m.Embeds = Array.Empty<Embed>(); m.Components = new ComponentBuilder().WithButton("Biblioteczka", $"panel:{component.User.Id}:nav:books", ButtonStyle.Secondary).WithButton("Menu główne", $"panel:{component.User.Id}:nav:home", ButtonStyle.Secondary).WithButton("Zamknij", $"panel:{component.User.Id}:close:x", ButtonStyle.Secondary).Build(); });
                return;
            }
            if (!Authorized(component) || p.Length != 3 || !_sessions.TryGetValue(p[1], out var session) || session.Owner != component.User.Id || session.Expires <= DateTimeOffset.UtcNow)
            {
                await component.RespondAsync("Sesja wygasła lub nie należy do Ciebie.", ephemeral: true);
                return;
            }
            if (p[2] == "close")
            {
                _sessions.TryRemove(p[1], out _);
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                await component.DeleteOriginalResponseAsync();
                return;
            }
            Require(component, session.Mode == "klub" ? Feature.BookClub : Feature.Library);
            if (p[2] == "results")
            {
                await component.UpdateAsync(m => { m.Content = "Wybierz wynik"; m.Embeds = Array.Empty<Embed>(); m.Components = Results(p[1], session); });
                return;
            }
            if (p[2].StartsWith("editions-"))
            {
                if (!int.TryParse(p[2][9..], out int selected) || selected < 0 || selected >= session.Books.Length)
                    throw new ArgumentException("Nieprawidłowy wynik.");
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                var editions = (await catalog.EditionsAsync(session.Books[selected])).Take(25).ToArray();
                if (editions.Length == 0)
                {
                    await component.FollowupAsync("Brak dostępnych wydań.", ephemeral: true);
                    return;
                }
                if (_sessions.Count >= 500)
                    throw new ArgumentException("Wyszukiwarka zajęta. Spróbuj później.");
                var key = Guid.NewGuid().ToString("N");
                var next = new Session(session.Owner, session.Mode, editions, DateTimeOffset.UtcNow.AddMinutes(10), p[1]);
                _sessions[key] = next;
                await component.ModifyOriginalResponseAsync(m => { m.Content = "Wybierz konkretne wydanie (do 25 wyników)."; m.Embeds = Array.Empty<Embed>(); m.Components = Results(key, next); });
                return;
            }
            if (p[2] == "select")
            {
                if (!int.TryParse(component.Data.Values.SingleOrDefault(), out var i) || i < 0 || i >= session.Books.Length)
                    throw new ArgumentException("Nieprawidłowy wynik.");
                var buttons = new ComponentBuilder();
                if (session.Mode == "klub")
                    buttons.WithButton("Zaproponuj w klubie", Id(p[1], "club-" + i), ButtonStyle.Success);
                else
                    buttons.WithButton("Chcę przeczytać", Id(p[1], "planowana-" + i), ButtonStyle.Success).WithButton("Czytam", Id(p[1], "czytana-" + i)).WithButton("Przeczytana", Id(p[1], "przeczytana-" + i));
                if (session.Books[i].Source == "openlibrary")
                    buttons.WithButton("Wybierz wydanie", Id(p[1], "editions-" + i), ButtonStyle.Primary, row: 1);
                buttons.WithButton("Wstecz", Id(p[1], "results"), ButtonStyle.Secondary, row: 1).WithButton("Menu główne", $"panel:{session.Owner}:nav:home", ButtonStyle.Secondary, row: 1).WithButton("Zamknij", Id(p[1], "close"), ButtonStyle.Secondary, row: 1);
                await component.UpdateAsync(m => { m.Content = "Wybrana książka"; m.Embed = Card(session.Books[i]); m.Components = buttons.Build(); });
                return;
            }
            var action = p[2].Split('-');
            if (action.Length != 2 || !int.TryParse(action[1], out var index) || index < 0 || index >= session.Books.Length)
                throw new ArgumentException("Nieprawidłowa operacja.");
            var book = session.Books[index];
            var owner = component.User.Id;
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var message = session.Mode == "klub" && action[0] == "club" ? await store.ChangeAsync(d =>
            {
                ClubLifecycle.RequireProposal(d, owner, book.Title, book.Author);
                d.Proposals.Add(new(d.NextId++, owner, book.Title, book.Author, book.Isbn, book.CoverUrl, book.SourceUrl));
                return "Dodano propozycję.";
            }) : await library.ChangeAsync(owner, d =>
            {
                if (session.Mode != "biblioteczka")
                    throw new ArgumentException("Nieprawidłowy cel.");
                var status = CommunityRules.BookStatus(action[0]);
                var entry = new Book(0, owner, book.Title, book.Author, book.Pages, DateTimeOffset.UtcNow, status, status == "przeczytana" ? book.Pages : 0, Isbn: book.Isbn, CoverUrl: book.CoverUrl, Source: book.Source, ExternalId: book.ExternalId, SourceUrl: book.SourceUrl);
                if (d.Books.Any(x => x.Owner == owner && BookIdentity.Same(x, entry)))
                    return "Książka już jest w biblioteczce.";
                if (d.Books.Count(x => x.Owner == owner) >= 5000)
                    throw new ArgumentException("Limit 5000 książek.");
                d.Books.Add(entry with
                {
                    Id = d.NextId++
                });
                return "Dodano do biblioteczki.";
            });
            await component.ModifyOriginalResponseAsync(m => { m.Content = message; m.Components = new ComponentBuilder().WithButton("Wyniki wyszukiwania", Id(p[1], "results"), ButtonStyle.Secondary).WithButton("Wstecz", $"panel:{owner}:nav:{(session.Mode == "klub" ? "club" : "books")}", ButtonStyle.Secondary).WithButton("Menu główne", $"panel:{owner}:nav:home", ButtonStyle.Secondary).WithButton("Zamknij", Id(p[1], "close"), ButtonStyle.Secondary).Build(); });
        }
        catch (Exception ex) { await Error(component, ex); }
    }
    private async Task Error(SocketInteraction i, Exception ex)
    {
        logger.LogWarning("Catalog interaction failed: {Type}", ex.GetType().Name);
        var msg = ex is ArgumentException ? Clip(ex.Message, 1000) : "Nie udało się wykonać operacji. Sprawdź plik lub spróbuj ponownie.";
        try
        {
            if (i.HasResponded)
                await i.FollowupAsync(msg, ephemeral: true);
            else
                await i.RespondAsync(msg, ephemeral: true);
        }
        catch (Exception e) { logger.LogWarning("Catalog response failed: {Type}", e.GetType().Name); }
    }
}
