using System.Text.Json;
using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.BookClub;
namespace OazaBot.Infrastructure;

public sealed class PrivacyFeature(BotSettings settings, CommunityStore store, LibraryRepository library, ILogger<PrivacyFeature> logger, PersonalErasureService? erasure = null, Func<bool>? active = null)
{
    public static SlashCommandBuilder Command() => new SlashCommandBuilder().WithName("moje-dane").WithDescription("Pobierz prywatny eksport swoich danych OazaBota na tym serwerze");
    public static SlashCommandBuilder PanelCommand() => new SlashCommandBuilder().WithName("prywatnosc").WithDescription("Prywatność, eksport i usuwanie własnych danych");
    public static object SelectOwn(CommunityData d, ulong owner) => new
    {
        Profile = d.Social.Profiles.GetValueOrDefault(owner),
        BookReferences = d.Integrations.BookReferences.Values.Where(x => x.Owner == owner).ToArray(),
        JournalPublications = d.Social.JournalPublications.Where(x => x.Owner == owner).ToArray(),
        NextReadPolls = d.Social.NextReadPolls.Where(x => x.Owner == owner).Select(x => new { x.Id, x.Channel, x.Deadline, x.Choices, x.Closed }).ToArray(),
        NextReadVotes = d.Social.NextReadPolls.Where(x => x.Votes.ContainsKey(owner)).Select(x => new { Poll = x.Id, Book = x.Votes[owner] }).ToArray(),
        Reminders = d.Reminders.Where(x => x.Owner == owner).ToArray(),
        Deliveries = d.ReminderDeliveries.Where(x => x.Owner == owner).ToArray(),
        ReadingGoals = d.ReadingGoals.Where(x => x.Key.StartsWith(owner.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":", StringComparison.Ordinal)).ToDictionary(),
        Club = new
        {
            MeetingAvailability = ClubMeetingPollRules.OwnAvailability(d, owner),
            Proposals = d.Proposals.Where(x => x.Owner == owner).ToArray(),
            Vote = d.Votes.TryGetValue(owner, out var vote) ? (int?)vote : null,
            Subscribed = d.ClubSubscribers.Contains(owner),
            PastProposals = d.ClubHistory.SelectMany(x => x.Proposals).Where(x => x.Owner == owner).ToArray(),
            CurrentProposal = d.CurrentClubBook?.Owner == owner ? d.CurrentClubBook : null
        },
        BuddyGroups = d.Social.Buddies.Where(x => x.Owner == owner).ToArray(),
        BuddyMemberships = d.Social.BuddyMembers.Where(x => x.User == owner).ToArray(),
        BingoEntries = d.Social.BingoEntries.Where(x => x.Owner == owner).ToArray(),
        Challenges = d.Social.Challenges.Where(x => x.Owner == owner).ToArray(),
        ChallengeMemberships = d.Social.ChallengeMembers.Where(x => x.User == owner).ToArray(),
        Audit = d.AccessAudit.Where(x => x.Actor == owner).ToArray()
    };
    public async Task ExportAsync(SocketInteraction c)
    {
        try
        {
            if (c.GuildId != settings.GuildId || c.User is not SocketGuildUser u)
                throw new ArgumentException("Brak dostępu.");
            if (erasure?.Pending(u.Id) == true)
                throw new ArgumentException("Najpierw ponów usuwanie.");
            await InteractionTelemetry.ObserveAsync(c, c.DeferAsync(ephemeral: true));
            var own = store.ExportOwnData(u.Id);
            var books = await library.ReadAsync(u.Id, d => d.Books.ToArray());
            using var stream = new MemoryStream();
            await JsonSerializer.SerializeAsync(stream, new
            {
                Version = 1,
                Guild = settings.GuildId,
                Owner = u.Id,
                ExportedAt = DateTimeOffset.UtcNow,
                Books = books,
                Data = own
            });
            stream.Position = 0;
            await c.FollowupWithFileAsync(stream, "moje-dane-oazabot.json", text: "Prywatny eksport danych z tego serwera. Może zawierać Twoje notatki i treści przypomnień. Nie udostępniaj pliku bez sprawdzenia.", ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception e) { logger.LogWarning("Personal export failed: {Type}", e.GetType().Name); if (c.HasResponded) await c.FollowupAsync("Nie udało się wyeksportować danych.", ephemeral: true); else await c.RespondAsync("Nie udało się wyeksportować danych.", ephemeral: true); }
    }
    private SocketGuildUser Own(SocketInteraction i) => i.GuildId == settings.GuildId && i.User is SocketGuildUser u ? u : throw new ArgumentException("Brak dostępu.");
    private static string Id(ulong owner, string key) => $"privacy:{owner}:{key}";
    public static readonly (PersonalDataCategories Flag, string Label)[] Categories = [
        (PersonalDataCategories.Library,"Biblioteczka, cele, bingo, głosy TBR, dziennik i powiązania"),(PersonalDataCategories.Profile,"Profil i zgody"),(PersonalDataCategories.Reminders,"Przypomnienia prywatne"),(PersonalDataCategories.Bingo,"Bingo"),(PersonalDataCategories.Buddy,"Buddy Read"),(PersonalDataCategories.Challenges,"Wyzwania"),(PersonalDataCategories.Club,"Klub książki")];
    public static PersonalDataCategories ParseCategories(IEnumerable<string> values)
    {
        PersonalDataCategories categories = 0;
        foreach (var value in values)
        {
            if (!int.TryParse(value, out int n) || !Categories.Any(c => (int)c.Flag == n))
                throw new ArgumentException("Nieprawidłowy wybór.");
            categories |= (PersonalDataCategories)n;
        }
        if (categories == 0)
            throw new ArgumentException("Wybierz co najmniej jedną kategorię.");
        return categories;
    }
    private async Task ShowPanel(SocketInteraction i, SocketGuildUser u)
    {
        var pending = erasure?.Pending(u.Id) == true;
        var running = active?.Invoke() != false;
        var b = PanelRows.Create().WithButton("Pobierz moje dane", Id(u.Id, "export"), disabled: pending, row: 0);
        if (running)
            b.WithButton("Ustawienia prywatności", $"social:{u.Id}:privacysettings", disabled: pending, row: 0);
        b.WithButton("Usuń wybrane dane", Id(u.Id, "selected"), ButtonStyle.Danger, disabled: erasure?.Enabled != true, row: 1).WithButton("Usuń wszystkie dane", Id(u.Id, "all"), ButtonStyle.Danger, disabled: erasure?.Enabled != true, row: 1);
        if (running && FeatureDependencies.Home(store.ReadAccess(), store.ReadIntegrations(), u))
            b.WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4);
        b.WithButton("Zamknij", Id(u.Id, "close"), ButtonStyle.Secondary, row: 4);
        var text = "Eksport i usuwanie dotyczą wyłącznie Twoich danych na tym serwerze. Usunięcie biblioteczki usuwa również kopie książek w bingo. Pełne usunięcie anuluje także Twoje przypomnienia grupowe. Wspólne grupy mogą przejść na innych uczestników; historia klubu zachowuje zbiorcze wyniki. Starsze wiadomości Discorda i kopie zapasowe nie znikają natychmiast. Minimalne identyfikatory pozostają w zabezpieczonym rejestrze usunięć.";
        if (!running)
            text += "\n\nSerwer nieaktywny. Eksport i usuwanie pozostają dostępne; pozostałe funkcje są zatrzymane.";
        if (erasure?.Enabled != true)
            text += "\n\nUsuwanie jest chwilowo niedostępne — skontaktuj się z operatorem.";
        if (pending)
            text += "\n\nPoprzednie usunięcie wymaga ponowienia. Ponów je lub skontaktuj się z operatorem.";
        text += "\n\n[Polityka prywatności](https://oazabot.runasp.net/privacy) · [Regulamin](https://oazabot.runasp.net/terms)";
        var embed = new EmbedBuilder().WithTitle("🔐 Prywatność i moje dane").WithDescription(text).Build();
        if (i is SocketMessageComponent c)
            await c.UpdateAsync(m => { m.Content = ""; m.Embed = embed; m.Components = PanelRows.Build(b); m.AllowedMentions = AllowedMentions.None; });
        else
            await i.RespondAsync(embed: embed, components: PanelRows.Build(b), ephemeral: true, allowedMentions: AllowedMentions.None);
    }
    public async Task OpenAsync(SocketSlashCommand c)
    {
        try
        {
            await ShowPanel(c, Own(c));
        }
        catch (Exception e) { await ReplyError(c, e); }
    }
    public async Task HandleAsync(SocketMessageComponent c)
    {
        try
        {
            var u = Own(c);
            var p = c.Data.CustomId.Split(':');
            if (p.Length != 3 || p[1] != u.Id.ToString())
                throw new ArgumentException("To nie Twój panel.");
            if (p[2] == "home")
            {
                await ShowPanel(c, u);
                return;
            }
            if (p[2] == "close")
            {
                await c.UpdateAsync(m => { m.Content = "Panel zamknięty."; m.Embeds = Array.Empty<Embed>(); m.Components = new ComponentBuilder().Build(); });
                return;
            }
            if (p[2] == "export")
            {
                await ExportAsync(c);
                return;
            }
            if (erasure?.Enabled != true)
                throw new ArgumentException("Usuwanie niedostępne.");
            if (p[2] is not ("all" or "selected"))
                throw new ArgumentException("Nieznana operacja.");
            var modal = new ModalBuilder().WithTitle("Potwierdź usunięcie").WithCustomId(Id(u.Id, p[2]));
            if (p[2] == "selected")
                modal.AddSelectMenu("Dane do usunięcia", "categories", Categories.Select(x => new SelectMenuOptionBuilder().WithLabel(x.Label).WithValue(((int)x.Flag).ToString())).ToList(), minValues: 1, maxValues: Categories.Length);
            modal.AddTextInput("Wpisz USUŃ, aby potwierdzić", "confirm", maxLength: 4);
            await c.RespondWithModalAsync(modal.Build());
        }
        catch (Exception e) { await ReplyError(c, e); }
    }
    public async Task HandleModalAsync(SocketModal m)
    {
        try
        {
            var u = Own(m);
            var p = m.Data.CustomId.Split(':');
            if (p.Length != 3 || p[1] != u.Id.ToString() || p[2] is not ("all" or "selected"))
                throw new ArgumentException("Nieprawidłowy formularz.");
            if (m.Data.Components.FirstOrDefault(x => x.CustomId == "confirm")?.Value != "USUŃ")
                throw new ArgumentException("Wpisz dokładnie USUŃ.");
            var categories = p[2] == "all" ? PersonalDataCategories.All : ParseCategories(m.Data.Components.FirstOrDefault(x => x.CustomId == "categories")?.Values ?? Array.Empty<string>());
            await InteractionTelemetry.ObserveAsync(m, m.DeferAsync(ephemeral: true));
            await (erasure ?? throw new ArgumentException("Usuwanie niedostępne.")).EraseAsync(u.Id, categories, true);
            await m.FollowupAsync("Usunięto wybrane dane z aktywnego magazynu. Otwórz nowy panel przez /oaza lub /prywatnosc.", ephemeral: true);
        }
        catch (Exception e) { await ReplyError(m, e); }
    }
    private async Task ReplyError(SocketInteraction i, Exception e)
    {
        logger.LogWarning("Privacy operation failed: {Type}", e.GetType().Name);
        var text = e is ArgumentException ? e.Message : "Nie potwierdzono zakończenia operacji. Ponów ją lub skontaktuj się z operatorem.";
        if (i.HasResponded)
            await i.FollowupAsync(text, ephemeral: true);
        else
            await i.RespondAsync(text, ephemeral: true);
    }

}
