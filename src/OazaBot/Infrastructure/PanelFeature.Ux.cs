using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.BookClub;
namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    private sealed record LibrarySearch(ulong Owner, string Query, DateTimeOffset Expires);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LibrarySearch> _librarySearches = new();
    public void InvalidateOwner(ulong owner)
    {
        foreach (var x in _referenceSelections.Where(x => x.Value.Owner == owner))
            _referenceSelections.TryRemove(x.Key, out _);
        foreach (var x in _librarySearches.Where(x => x.Value.Owner == owner))
            _librarySearches.TryRemove(x.Key, out _);
    }
    private static string Uid(SocketGuildUser user, string key) => Id(user.Id, "ux", key);
    private static string Mid(SocketGuildUser user, string key) => Id(user.Id, "modal", "ux." + key);
    private static int LocalYear => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).Year;
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).DateTime);
    private static string DateKey(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    private static DateOnly ParseDay(string key) => DateOnly.ParseExact(key, "yyyyMMdd", CultureInfo.InvariantCulture);
    private static string BookStatusLabel(string status) => status switch { "czytana" => "Czytam", "planowana" => "Chcę przeczytać", "przeczytana" => "Ukończone", "porzucona" => "Porzucone", _ => "Wszystkie" };
    private async Task<string> HomeSummary(SocketGuildUser user)
    {
        var policy = store.ReadAccess();
        var roles = ((IGuildUser)user).RoleIds;
        bool Can(Feature f) => FeatureAccessService.Evaluate(policy, f, (IGuildUser)user).Allowed;
        var own = Can(Feature.Library) ? await library.ReadAsync(user.Id, d => d.Books) : [];
        return store.Read(d =>
        {
            var finished = own.Where(b => b.Status == "przeczytana" && b.Finished.Year == LocalYear).ToArray();
            var stats = (Count: finished.Length, Pages: finished.Sum(b => (long)b.Pages));
            var goal = d.ReadingGoals.GetValueOrDefault(CommunityRules.GoalKey(user.Id, LocalYear));
            var active = own.Count(b => b.Status == "czytana");
            var reminder = d.Reminders.Where(r => r.Owner == user.Id && r.Channel == 0 && !r.Paused).OrderBy(r => r.Due).FirstOrDefault();
            return (Admin(user) ? "**Dostęp administracyjny**\n" : "**Twój panel**\n") + (Can(Feature.Library) ? $"**Twój rok {LocalYear}**\n📚 {stats.Count} książek • {stats.Pages} stron\nCzytasz: {active}" + (goal > 0 ? $" • Cel: {stats.Count}/{goal}" : "") : Admin(user) ? "🔒 Biblioteczka: " + FeatureAccessService.Evaluate(policy, Feature.Library, (IGuildUser)user).Message : "") +
                (Can(Feature.Reminders) ? (reminder is null ? "\n\nBrak nadchodzących przypomnień." : $"\n\n🔔 {Clip(reminder.Text, 150)} • <t:{reminder.Due.ToUnixTimeSeconds()}:R>") : Admin(user) ? "\n🔒 Przypomnienia: " + FeatureAccessService.Evaluate(policy, Feature.Reminders, (IGuildUser)user).Message : "") +
                (Can(Feature.BookClub) ? (d.VotingOpen ? $"\n📖 Głosowanie klubowe: {Clip(d.RoundName, 100)}" : "") + (d.CurrentClubBook is { } book ? $"\n📖 Aktualna lektura: {Clip(book.Title, 120)}" : "") : Admin(user) ? "\n🔒 Klub: " + FeatureAccessService.Evaluate(policy, Feature.BookClub, (IGuildUser)user).Message : "");
        });
    }
    private string AdminSummary(SocketGuildUser user)
    {
        var policy = store.ReadAccess();
        var roles = ((IGuildUser)user).RoleIds;
        return store.Read(d => $"Włączone kanały Auto Threads: {channels.List().Length}\nPytanie dnia: {(d.Daily is null ? "wyłączone" : $"<#{d.Daily.Channel}> • {d.Daily.Time}")}" + (FeatureAccessService.Evaluate(policy, Feature.BookClub, (IGuildUser)user).Allowed ? $"\nGłosowanie: {(d.VotingOpen ? "otwarte" : "zamknięte")}" : "") + (FeatureAccessService.Evaluate(policy, Feature.Reminders, (IGuildUser)user).Allowed ? $"\nPrzypomnienia grupowe: {d.Reminders.Count(r => r.Channel != 0)}" : ""));
    }
    private string ThreadSummary() => channels.List().Length == 0 ? "Nie skonfigurowano jeszcze kanałów." : "Aktywne kanały:\n" + string.Join("\n", channels.List().Take(50).Select(x => $"• <#{x}>"));
    private string DailySummary() => store.Read(d => $"Publikacja: {(d.Daily is null ? "wyłączona" : $"<#{d.Daily.Channel}> • {d.Daily.Time} (czas polski)")}\nPula: {d.Questions.Count} pytań" + (d.Questions.Count > 0 ? $"\n\n**Następne pytanie**\n{d.Questions[d.NextQuestion % d.Questions.Count]}" : ""));
    private string ClubSummary(SocketGuildUser user, bool management) => store.Read(d =>
    {
        var lines = new List<string>();
        var phase = ClubLifecycle.Phase(d);
        if (d.CurrentClubBook is { } book)
        {
            lines.Add("**📖 Aktualna lektura**");
            lines.Add(Clip(book.Title, 180) + " — " + Clip(book.Author, 120));
            if (d.Meeting is { } m && m.BookId == book.Id)
                lines.Add($"Spotkanie: <t:{m.Start.ToUnixTimeSeconds()}:F> • [Wydarzenie Discorda](https://discord.com/events/{user.Guild.Id}/{m.EventId})");
            else if (d.Integrations.Club.MeetingPoll)
            {
                if (ClubMeetingPollRules.Current(d)?.Open == true)
                    lines.Add("🗓️ Trwa ankieta terminów — wybierz swoją dostępność.");
                else if (ClubMeetingPollRules.SelectedDate(d) is { } selected)
                    lines.Add($"Spotkanie: <t:{selected.ToUnixTimeSeconds()}:F>");
            }
            var mapped = d.Integrations.Get(IntegrationSlot.ClubDiscussion);
            var discussion = mapped != 0 ? mapped : d.ClubDiscussionChannel;
            if (discussion != 0 && user.Guild.GetTextChannel(discussion) is { } channel && user.GetPermissions(channel).ViewChannel)
                lines.Add($"Dyskusja: <#{channel.Id}>");
        }
        else
            lines.Add("Nie wybrano jeszcze aktualnej lektury.");
        lines.Add("");
        lines.Add("**🗳️ " + Clip(d.RoundName, 100) + " — " + ClubLifecycle.Label(phase) + "**");
        lines.Add($"Propozycje: {d.Proposals.Count} • Oddane głosy: {d.Votes.Count}");
        if (d.VotingOpen && d.VotingDeadline is { } end)
            lines.Add($"Koniec głosowania: <t:{end.ToUnixTimeSeconds()}:R>");
        if (d.Votes.TryGetValue(user.Id, out int vote))
            lines.Add("Twój głos: " + Clip(d.Proposals.FirstOrDefault(x => x.Id == vote)?.Title ?? "—", 180));
        lines.Add("");
        lines.Add("Powiadomienia DM: " + (d.Integrations.Club.ClubDm ? (d.ClubSubscribers.Contains(user.Id) ? "włączone" : "wyłączone") : "wyłączone na serwerze"));
        if (d.Integrations.Club.ReadingArchive)
            lines.Add($"Archiwum: {d.ReadingArchive.Count} lektur");
        if (management)
            lines.Add("Widoczność wyników w trakcie: " + (d.HideLiveResults ? "ukryte" : "widoczne"));
        return string.Join("\n", lines);
    });
    private static string ReminderRoute(Reminder r) => r.Channel == 0 ? "reminders" : "reminderadmin";
    private string ReminderSummary(SocketGuildUser user, bool group) => store.Read(d =>
    {
        var own = d.Reminders.Where(r => group ? r.Channel != 0 : r.Owner == user.Id && r.Channel == 0).OrderBy(r => r.Due).ToArray();
        return $"{(group ? "Grupowe" : "Prywatne")} przypomnienia: {own.Length}" + (own.Length == 0 ? "" : $"\nNajbliższe: {Clip(own[0].Text, 150)} • <t:{own[0].Due.ToUnixTimeSeconds()}:R>" + (group ? $" • <#{own[0].Channel}>" : ""));
    });
    private bool Visible(Action action, SocketGuildUser user)
    {
        if (action.Module == "books" && action.Id == "discussionsearch")
            return store.ReadIntegrations().Club.LinkedDiscovery;
        if (action.Module == "books" && action.Id == "discussions")
            return store.ReadIntegrations().Club.ShelfDiscussionDiscovery;
        if (action.Module == "books" && action.Id == "unlinkreference")
            return store.ReadIntegrations().BookReferences.Values.Any(x => x.Owner == user.Id);
        if (action.Module == "books" && action.Id is "linkpost" or "unlinkpost" or "linkreference")
            return store.ReadIntegrations().Club.AuthorBookLinks;
        if (action.Module == "books" && action.Id is "postep" or "status" or "ocena" or "szczegoly" or "usun" or "strony")
            return false;
        if (action.Module == "club")
            return store.Read(d => action.Id switch
            {
                "proponuj" or "szukaj" or "wycofaj" or "moderuj" => ClubLifecycle.Phase(d) == ClubPhase.Collecting,
                "otworz" => ClubLifecycle.Phase(d) == ClubPhase.Collecting && d.Proposals.Count >= 2,
                "karta" or "zamknij" => d.VotingOpen,
                "subscribe" => d.Integrations.Club.ClubDm || d.ClubSubscribers.Contains(user.Id),
                "unvote" => d.VotingOpen && d.Votes.ContainsKey(user.Id),
                "reset" => ClubLifecycle.Phase(d) != ClubPhase.Voting,
                "current" => ClubLifecycle.Phase(d) == ClubPhase.Results,
                "wydarzenie" => d.CurrentClubBook is { } externalBook && d.Meeting?.BookId != externalBook.Id && d.Integrations.PendingClubEvent is null,
                "wydarzenie-glosowe" => d.Integrations.Club.NativeVoiceEvent && d.Integrations.Get(IntegrationSlot.ClubVoice) != 0 && d.CurrentClubBook is { } voiceBook && d.Meeting?.BookId != voiceBook.Id && d.Integrations.PendingClubEvent is null && (!d.Integrations.Club.MeetingPoll || ClubMeetingPollRules.Current(d)?.Open != true),
                "odzyskaj-wydarzenie" or "zwolnij-wydarzenie" => d.Integrations.PendingClubEvent is not null,
                "odlacz-wydarzenie" => d.Meeting is not null && d.Integrations.PendingClubEvent is null,
                "terminy" or "terminy-admin" => d.Integrations.Club.MeetingPoll && ClubMeetingPollRules.Current(d) is not null,
                "ankieta-termin" => d.Integrations.PendingClubEvent is null && d.Integrations.Club.MeetingPoll && d.CurrentClubBook is { } book && d.Meeting?.BookId != book.Id && ClubMeetingPollRules.Current(d)?.Open != true,
                "ogloszenie-spotkania" => d.Integrations.Club.MeetingAnnouncements && d.Integrations.Get(IntegrationSlot.ClubAnnouncements) != 0 && d.Meeting is { } notice && notice.BookId == d.CurrentClubBook?.Id && notice.Start > DateTimeOffset.UtcNow && d.Integrations.PendingClubNotice is null,
                "odzyskaj-ogloszenie" or "zwolnij-ogloszenie" => d.Integrations.PendingClubNotice is not null,
                "archiwum-odzyskaj" or "archiwum-zwolnij" => d.Integrations.PendingArchiveCard is not null,
                "archiwum" or "archiwum-dodaj" => d.Integrations.Club.ReadingArchive,
                "karta-miesiaca" => d.Integrations.Club.MonthlyCard && d.CurrentClubBook is not null && d.Integrations.Get(IntegrationSlot.ClubCurrentBook) != 0 && d.Integrations.PendingClubCardChannel == 0,
                "odzyskaj-karte" or "zwolnij-karte" => d.Integrations.PendingClubCardChannel != 0,
                "wyniki" => ClubLifecycle.Phase(d) is ClubPhase.Results or ClubPhase.Reading || d.VotingOpen && !d.HideLiveResults,
                _ => true
            });
        return true;
    }
    private static ComponentBuilder Back(SocketGuildUser user, string route) => PanelRows.Create()
        .WithButton("Wstecz", Id(user.Id, "nav", route), ButtonStyle.Secondary, row: 4)
        .WithButton("Menu główne", Id(user.Id, "nav", "home"), ButtonStyle.Secondary, row: 4)
        .WithButton("Zamknij", Id(user.Id, "close", "x"), ButtonStyle.Secondary, row: 4);
    private static async Task Update(SocketMessageComponent component, string title, string body, ComponentBuilder buttons)
    {
        var embed = EmbedFor(title, body);
        var components = PanelRows.Build(buttons);
        if (component.HasResponded)
            await Finish(component, embed, components);
        else
            await component.UpdateAsync(m => { m.Content = ""; m.Embed = embed; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
    }
    private static async Task Finish(SocketInteraction interaction, Embed embed, MessageComponent components)
        => await interaction.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = embed; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
    private async Task Result(SocketMessageComponent component, SocketGuildUser user, string route, string result)
    {
        var (e, c) = await Render(user, route, result);
        if (component.HasResponded)
            await Finish(component, e, c);
        else
            await component.UpdateAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
    }
    private async Task<bool> StartUxAsync(SocketMessageComponent component, SocketGuildUser user, Action action)
    {
        if (action.Module == "books")
        {
            if (action.Id == "discussionsearch")
            {
                await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Szukaj powiązanych dyskusji").WithCustomId(Mid(user, "discussionsearch"))
                    .AddTextInput("Tytuł, autor książki lub ISBN", "query", maxLength: 180)
                    .AddTextInput("Autor postu (nazwa lub ID, opcjonalnie)", "creator", required: false, maxLength: 100).Build());
                return true;
            }
            if (action.Id == "discussions")
            {
                await ShelfDiscussionsAsync(component, user, "planowana", 0);
                return true;
            }
            if (action.Id == "lista")
            {
                await BookList(component, user, "all", 0);
                return true;
            }
            if (action.Id == "import")
            {
                await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Import Goodreads").WithCustomId(Mid(user, "import")).AddFileUpload("Plik CSV", "file", minValues: 1, maxValues: 1).Build());
                return true;
            }
            if (action.Id == "export")
            {
                await catalogUi.ExportAsync(component);
                return true;
            }
        }
        if (action.Id == "szukaj" && action.Module is "books" or "club")
        {
            await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Wyszukaj książkę").WithCustomId(Mid(user, "search." + action.Module)).AddTextInput("Tytuł, autor lub ISBN", "query", placeholder: "np. Navola", maxLength: 180).Build());
            return true;
        }
        if (action.Module == "reminders")
        {
            if (action.Id is "lista" or "lista-grupowa" or "anuluj")
            {
                await ReminderList(component, user, action.Id == "lista-grupowa", 0);
                return true;
            }
            if (action.Id is "termin" or "termin-grupowy")
            {
                await Calendar(component, user, action.Id == "termin" ? "reminder" : "group", Today);
                return true;
            }
        }
        if (action.Module == "club")
        {
            if (action.Id == "archiwum")
            {
                await ArchiveCard(component, user, 0);
                return true;
            }
            if (action.Id == "lista" && store.ReadIntegrations().Club.CandidateCards)
            {
                await CandidateCard(component, user, store.Read(d => d.RoundId), 0);
                return true;
            }
            if (action.Id == "terminy" || action.Id == "terminy-admin")
            {
                await MeetingPollView(component, user, action.Id == "terminy-admin");
                return true;
            }
            if (action.Id == "visibility")
            {
                if (!ClubAdmin(user))
                    throw new ArgumentException("Brak uprawnień.");
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                var hiddenValue = await store.ChangeAsync(d => { d.HideLiveResults = !d.HideLiveResults; CommunityStore.RecordAdmin(d, user.Id, "Ustawiono widoczność wyników", d.HideLiveResults ? "ukryte" : "widoczne"); return d.HideLiveResults; });
                await Result(component, user, "clubadmin", hiddenValue ? "Wyniki będą ukryte podczas głosowania." : "Wyniki będą widoczne.");
                return true;
            }
            if (action.Id == "current")
            {
                if (!ClubAdmin(user))
                    throw new ArgumentException("Brak uprawnień.");
                await CurrentBookList(component, user);
                return true;
            }
            if (action.Id == "wycofaj")
            {
                await ProposalList(component, user, 0);
                return true;
            }
            if (action.Id == "moderuj")
            {
                if (!ClubAdmin(user))
                    throw new ArgumentException("Brak uprawnień.");
                await ProposalList(component, user, 0, true);
                return true;
            }
            if (action.Id == "otworz")
            {
                await Calendar(component, user, "round-" + store.Read(d => d.RoundId), Today);
                return true;
            }
            if (action.Id == "wydarzenie")
            {
                await Calendar(component, user, "event", Today);
                return true;
            }
            if (action.Id is "reset" or "zamknij" or "unvote" or "subscribe")
            {
                if (action.Id == "subscribe")
                {
                    await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                    var enabled = await store.ChangeAsync(d => { if (d.ClubSubscribers.Remove(user.Id)) { d.ClubNotified.Remove(user.Id); d.ClubPending.Remove(user.Id); return false; } if (!d.Integrations.Club.ClubDm) throw new ArgumentException("Powiadomienia klubowe są wyłączone."); d.ClubSubscribers.Add(user.Id); return true; });
                    await Result(component, user, "club", enabled ? "Włączono powiadomienia DM." : "Wyłączono powiadomienia DM.");
                    return true;
                }
                if (action.Id == "unvote")
                {
                    await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                    var ok = await store.ChangeAsync(d => d.VotingOpen && (d.VotingDeadline is null || d.VotingDeadline > DateTimeOffset.UtcNow) && d.Votes.Remove(user.Id));
                    await Result(component, user, "club", ok ? "Wycofano głos." : "Głosowanie niedostępne.");
                    return true;
                }
                var round = store.Read(d => d.RoundId);
                await Confirm(component, user, "clubadmin", action.Id + "-" + round, action.Id == "reset" ? "Rozpocząć nową rundę? Propozycje i głosy zostaną wyczyszczone, historia i aktualna lektura pozostaną." : "Zamknąć głosowanie i zachować wyniki?");
                return true;
            }
        }
        if (action.Module == "daily")
        {
            if (action.Id is "lista" or "usun" or "edytuj")
            {
                await QuestionList(component, user, 0);
                return true;
            }
            if (action.Id == "wylacz")
            {
                await Confirm(component, user, "daily", "wylacz", "Wstrzymać codzienną publikację?");
                return true;
            }
            if (action.Id == "teraz")
            {
                await Confirm(component, user, "daily", "teraz", "Opublikować następne pytanie teraz?");
                return true;
            }
        }
        if (action.Module == "threads")
        {
            await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Wybierz kanał").WithCustomId(Mid(user, "thread." + action.Id))
                .AddSelectMenu("Kanał tekstowy", "kanal", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]).Build());
            return true;
        }
        return false;
    }
    private static string Short(string text, int n = 95) => Clip(text.Replace('\n', ' ').Replace('\r', ' '), n);
    private static void Pager(ComponentBuilder b, SocketGuildUser user, string key, int page, int total, int size = 20)
    {
        b.WithButton("◀ Poprzednia", Uid(user, key + "." + (page - 1)), ButtonStyle.Secondary, disabled: page == 0, row: 2)
         .WithButton("Następna ▶", Uid(user, key + "." + (page + 1)), ButtonStyle.Secondary, disabled: (page + 1) * size >= total, row: 2);
    }
    private async Task BookList(SocketMessageComponent component, SocketGuildUser user, string filter, int page)
    {
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var (embed, components) = await LibraryPage(user, filter, page);
        await Finish(component, embed, components);
    }
    private async Task<(Embed, MessageComponent)> LibraryPage(SocketGuildUser user, string filter, int page)
    {
        var query = "";
        if (filter.StartsWith("q-"))
        {
            if (!_librarySearches.TryGetValue(filter[2..], out var search) || search.Owner != user.Id || search.Expires <= DateTimeOffset.UtcNow)
                throw new ArgumentException("Wyszukiwanie wygasło.");
            query = search.Query;
        }
        var items = await library.ReadAsync(user.Id, d => d.Books.Where(b => b.Owner == user.Id && (filter == "all" || filter.StartsWith("q-") && (b.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || b.Author.Contains(query, StringComparison.OrdinalIgnoreCase)) || b.Status == filter)).OrderByDescending(b => b.Id).ToArray());
        page = Math.Clamp(page, 0, Math.Max(0, (items.Length - 1) / 20));
        var b = Back(user, "books");
        var filters = new SelectMenuBuilder().WithCustomId(Uid(user, "shelf")).WithPlaceholder("Wybierz półkę");
        foreach (var status in new[] { "all", "czytana", "planowana", "przeczytana", "porzucona" })
            filters.AddOption(BookStatusLabel(status), status, isDefault: status == filter);
        b.WithSelectMenu(filters, row: 0);
        var slice = items.Skip(page * 20).Take(20).ToArray();
        if (slice.Length > 0)
        {
            var menu = new SelectMenuBuilder().WithCustomId(Uid(user, "book")).WithPlaceholder("Otwórz książkę");
            foreach (var x in slice)
                menu.AddOption(Short(x.Title), x.Id.ToString(), Short(x.Author + " • " + BookStatusLabel(x.Status)));
            b.WithSelectMenu(menu, row: 1);
        }
        Pager(b, user, "books." + filter, page, items.Length);
        b.WithButton("Szukaj w moich książkach", Uid(user, "librarysearch"), row: 3);
        return (EmbedFor("📚 " + (query.Length > 0 ? "Wyniki: " + Clip(query, 100) : BookStatusLabel(filter)), $"{items.Length} książek • strona {page + 1}/{Math.Max(1, (items.Length + 19) / 20)}\n" + (slice.Length == 0 ? "Brak książek." : string.Join("\n", slice.Select(x => $"• **{Short(x.Title, 100)}** — {Short(x.Author, 70)}" + (x.Status == "czytana" && x.Pages > 0 ? $" • {Math.Round(100.0 * x.Progress / x.Pages)}%" : ""))))), PanelRows.Build(b));
    }
    private async Task BookDetail(SocketMessageComponent component, SocketGuildUser user, int id)
    {
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var (embed, components) = await RenderBookDetail(user, id);
        await Finish(component, embed, components);
    }
    private async Task<(Embed, MessageComponent)> RenderBookDetail(SocketGuildUser user, int id, string? result = null)
    {
        var x = await library.GetAsync(user.Id, id) ?? throw new ArgumentException("Książki nie ma już w biblioteczce.");
        var b = Back(user, "books").WithButton("Moje książki", Uid(user, "books.all.0"), ButtonStyle.Secondary, row: 3);
        b.WithButton("Postęp", Uid(user, "bookedit." + id + ".postep"), disabled: x.Pages == 0, row: 0)
         .WithButton("Ukończyłem", Uid(user, "bookdone." + id), ButtonStyle.Success, disabled: x.Status == "przeczytana", row: 0)
         .WithButton("Oceń", Uid(user, "bookedit." + id + ".ocena"), row: 0);
        b.WithButton("Status", Uid(user, "bookedit." + id + ".status"), row: 1).WithButton("Liczba stron", Uid(user, "bookedit." + id + ".strony"), row: 1)
         .WithButton("Usuń", Uid(user, "bookremove." + id), ButtonStyle.Danger, row: 1);
        var pct = x.Pages > 0 ? Math.Clamp((int)Math.Round(100.0 * (x.Status == "przeczytana" ? x.Pages : x.Progress) / x.Pages), 0, 100) : 0;
        var progressBar = new string('■', pct / 10) + new string('□', 10 - pct / 10);
        if (x.Status == "przeczytana")
            b.WithButton("Data ukończenia", Uid(user, "bookdate." + id), row: 2);
        var e = new EmbedBuilder().WithTitle(Clip(x.Title, 256)).WithDescription($"{x.Author}\n{BookStatusLabel(x.Status)}\n{(x.Pages > 0 ? $"{progressBar} {pct}% • {(x.Status == "przeczytana" ? x.Pages : x.Progress)}/{x.Pages} stron" : "Nieznana liczba stron")}\nOcena: {(x.Rating is { } rating ? $"{rating}/10" : "—")}\n" + (x.Status == "przeczytana" ? $"Ukończono: {(x.Finished == DateTimeOffset.MinValue ? "brak daty" : x.Finished.ToString("dd.MM.yyyy"))}\n" : "") + Clip(x.Note, 1000) + (result is null ? "" : "\n\n" + Clip(result, 200))).WithColor(new Color(0xD6A34A));
        if (CatalogJson.SafeCover(x.CoverUrl) is { } cover)
            e.WithThumbnailUrl(cover);
        if (store.ReadIntegrations().Club.LinkedDiscovery)
            b.WithButton("Powiązane wiadomości", Uid(user, "bookreferences." + id), row: 2);
        if (store.ReadIntegrations().Club.AuthorBookLinks)
            b.WithButton("Powiąż wiadomość", Uid(user, "booklinkreference." + id), row: 3);
        var connected = ConnectedContentService.FindVisible(store, user, x);
        if (connected.Length > 0)
        {
            // Embed fields are limited to 1024 characters; show a small, bounded preview.
            const int limit = 3;
            e.AddField("🌴 Ta książka w Oazie", string.Join("\n", connected.Take(limit).Select(l => "• " + DiscussionDescription(user, l))) +
                (connected.Length > limit ? $"\nPokazano {limit} z {connected.Length} dostępnych powiązań." : ""));
        }
        return (e.Build(), PanelRows.Build(b));
    }
    private async Task ReminderList(SocketMessageComponent component, SocketGuildUser user, bool group, int page)
    {
        if (group && !Admin(user))
            throw new ArgumentException("Brak uprawnień.");
        var list = store.Read(d => d.Reminders.Where(r => group ? r.Channel != 0 : r.Owner == user.Id && r.Channel == 0).OrderBy(r => r.Due).ToArray());
        page = Math.Clamp(page, 0, Math.Max(0, (list.Length - 1) / 20));
        var b = Back(user, group ? "reminderadmin" : "reminders");
        var slice = list.Skip(page * 20).Take(20).ToArray();
        if (slice.Length > 0)
        {
            var menu = new SelectMenuBuilder().WithCustomId(Uid(user, "reminder")).WithPlaceholder("Wybierz przypomnienie");
            foreach (var x in slice)
                menu.AddOption(Short(x.Text), x.Id.ToString(), (x.Paused ? "Wstrzymane • " : "") + TimeZoneInfo.ConvertTime(x.Due, Warsaw).ToString("dd.MM.yyyy HH:mm"));
            b.WithSelectMenu(menu);
        }
        Pager(b, user, "reminders." + (group ? "group" : "own"), page, list.Length);
        await Update(component, group ? "🔔 Przypomnienia grupowe" : "🔔 Moje przypomnienia", list.Length == 0 ? (group ? "Brak przypomnień grupowych." : "Nie masz aktywnych przypomnień.") : string.Join("\n", slice.Select(x => $"• <t:{x.Due.ToUnixTimeSeconds()}:R> — {Short(x.Text, 100)}{(group ? $" • <#{x.Channel}>" : "")}{(x.Paused ? " (wstrzymane)" : "")}")), b);
    }
    private Reminder GetReminder(SocketGuildUser user, int id) => store.FindReminder(user.Id, id, Admin(user)) ?? throw new ArgumentException("Przypomnienie nie istnieje.");
    private async Task ReminderDetail(SocketMessageComponent c, SocketGuildUser u, int id)
    {
        var r = GetReminder(u, id);
        var b = Back(u, ReminderRoute(r)).WithButton("Edytuj treść", Uid(u, "remedit." + id), row: 0)
            .WithButton("Przesuń o 15 min", Uid(u, "remdelay." + id), row: 0)
            .WithButton("Usuń przypomnienie", Uid(u, "remremove." + id), ButtonStyle.Danger, row: 0)
            .WithButton("Zmień termin", Uid(u, "calendar.reschedule-" + id + "." + DateKey(Today)), row: 1)
            .WithButton(r.Paused ? "Wznów" : "Wstrzymaj", Uid(u, "rempause." + id), row: 1);
        await Update(c, r.Channel == 0 ? "🔔 Przypomnienie prywatne" : "🔔 Przypomnienie grupowe", $"{r.Text}" + (r.Channel == 0 ? "" : $"\nKanał: <#{r.Channel}>") + $"\n\n<t:{r.Due.ToUnixTimeSeconds()}:F>\n{(CommunityRules.RepeatLabel(r.RepeatMinutes) + (r.Paused ? " • wstrzymane" : ""))}", b);
    }
    private async Task CurrentBookList(SocketMessageComponent c, SocketGuildUser u)
    {
        if (!ClubAdmin(u))
            throw new ArgumentException("Brak uprawnień.");
        var items = store.Read(d => ClubLifecycle.Phase(d) != ClubPhase.Results ? Array.Empty<Proposal>() : d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v => v == p.Id)).ToArray());
        var b = Back(u, "clubadmin");
        if (items.Length > 0)
        {
            int row = 0;
            foreach (var group in items.Chunk(25))
            {
                var select = new SelectMenuBuilder().WithCustomId(Uid(u, "current." + row)).WithPlaceholder("Wybierz lekturę");
                foreach (var p in group)
                    select.AddOption(Short(p.Title), p.Id.ToString(), Short(p.Author));
                b.WithSelectMenu(select, row: row++);
            }
        }
        await Update(c, "Aktualna lektura", items.Length == 0 ? "Brak propozycji po zakończeniu głosowania." : "Wybierz książkę, którą będzie czytał klub.", b);
    }
    private async Task ProposalList(SocketMessageComponent c, SocketGuildUser u, int page, bool moderation = false)
    {
        if (moderation && !ClubAdmin(u))
            throw new ArgumentException("Brak uprawnień.");
        var list = store.Read(d => ClubLifecycle.Phase(d) != ClubPhase.Collecting ? Array.Empty<Proposal>() : d.Proposals.Where(p => moderation || p.Owner == u.Id).ToArray());
        page = Math.Clamp(page, 0, Math.Max(0, (list.Length - 1) / 20));
        var b = Back(u, moderation ? "clubadmin" : "club");
        if (list.Length > 0)
        {
            var menu = new SelectMenuBuilder().WithCustomId(Uid(u, moderation ? "modproposal" : "proposal")).WithPlaceholder("Wybierz propozycję");
            foreach (var p in list.Skip(page * 20).Take(20))
                menu.AddOption(Short(p.Title), p.Id.ToString(), Short(p.Author));
            b.WithSelectMenu(menu, row: 0);
        }
        if (moderation)
            Pager(b, u, "modlist", page, list.Length);
        await Update(c, moderation ? "Moderacja propozycji" : "Moje propozycje", list.Length == 0 ? "Brak propozycji do usunięcia." : "Wybierz książkę.", b);
    }
    private static string QuestionKey(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
    private async Task QuestionList(SocketMessageComponent c, SocketGuildUser u, int page)
    {
        if (!Admin(u))
            throw new ArgumentException("Brak uprawnień.");
        var list = store.Read(d => d.Questions.ToArray());
        page = Math.Clamp(page, 0, Math.Max(0, (list.Length - 1) / 20));
        var b = Back(u, "daily");
        var slice = list.Skip(page * 20).Take(20).ToArray();
        if (slice.Length > 0)
        {
            var menu = new SelectMenuBuilder().WithCustomId(Uid(u, "question")).WithPlaceholder("Wybierz pytanie");
            for (int i = 0; i < slice.Length; i++)
                menu.AddOption(Short(slice[i]), (page * 20 + i) + "-" + QuestionKey(slice[i]));
            b.WithSelectMenu(menu);
        }
        Pager(b, u, "questions", page, list.Length);
        await Update(c, "Pula pytań", $"{list.Length} pytań\n" + string.Join("\n", slice.Select(x => "• " + Short(x, 100))), b);
    }
    private static int ValidateQuestion(CommunityData d, string key)
    {
        var p = key.Split('-');
        if (p.Length != 2 || !int.TryParse(p[0], out int i) || i < 0 || i >= d.Questions.Count || QuestionKey(d.Questions[i]) != p[1])
            throw new ArgumentException("Pula się zmieniła. Otwórz ją ponownie.");
        return i;
    }
    private async Task Confirm(SocketMessageComponent c, SocketGuildUser u, string route, string key, string text)
        => await Update(c, "Potwierdź", text, PanelRows.Confirmation(Uid(u, "confirm." + route + "." + key), (route is "reminders" or "reminderadmin") && key.StartsWith("remove-") ? Uid(u, "remdetail." + key[7..]) : Id(u.Id, "nav", route), (route is "reminders" or "reminderadmin") && key.StartsWith("remove-") ? "Tak, usuń przypomnienie" : "Tak, potwierdzam"));
    private string DateRoute(SocketGuildUser u, string mode) => mode == "group" ? "reminderadmin" : mode.StartsWith("reschedule-") ? ReminderRoute(GetReminder(u, int.Parse(mode[11..]))) : mode == "reminder" ? "reminders" : mode == "daily" ? "daily" : "clubadmin";
    private void CheckDateAccess(SocketGuildUser user, string mode)
    {
        if (mode.StartsWith("reschedule-"))
        {
            GetReminder(user, int.Parse(mode[11..]));
            return;
        }
        if (mode.StartsWith("round-"))
        {
            if (!ClubAdmin(user))
                throw new ArgumentException("Brak uprawnień.");
            return;
        }
        if (mode != "reminder" && !Admin(user))
            throw new ArgumentException("Brak uprawnień.");
    }
    private async Task Calendar(SocketMessageComponent c, SocketGuildUser u, string mode, DateOnly start)
    {
        CheckDateAccess(u, mode);
        var now = Today;
        var last = now.AddYears(1);
        var days = DateWindow.Forward(start, now, last);
        var b = Back(u, DateRoute(u, mode));
        var select = new SelectMenuBuilder().WithCustomId(Uid(u, "date." + mode + ".0")).WithPlaceholder("Wybierz dzień");
        foreach (var day in days)
            select.AddOption((day == now ? "Dzisiaj — " : day == now.AddDays(1) ? "Jutro — " : "") + day.ToString("dddd, d MMMM", Polish), DateKey(day));
        b.WithSelectMenu(select, row: 0);
        b.WithButton("◀ 2 tygodnie", Uid(u, "calendar." + mode + "." + DateKey(days[0].AddDays(-DateWindow.Size))), ButtonStyle.Secondary, disabled: days[0] <= now, row: 1)
         .WithButton("2 tygodnie ▶", Uid(u, "calendar." + mode + "." + DateKey(days[^1].AddDays(1))), ButtonStyle.Secondary, disabled: days[^1] >= last, row: 1);
        if (mode.StartsWith("round-"))
            b.WithButton("Bez terminu", Uid(u, "roundnone." + mode[6..]), row: 2);
        await Update(c, "📅 Wybierz datę", $"{days[0]:dd.MM.yyyy} – {days[^1]:dd.MM.yyyy}\nCzas polski.", b);
    }
    private async Task PastCalendar(SocketMessageComponent c, SocketGuildUser u, int book, DateOnly end)
    {
        if (!c.HasResponded)
            await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
        if ((await library.GetAsync(u.Id, book))?.Status != "przeczytana")
            throw new ArgumentException("Książka niedostępna.");
        var now = Today;
        var first = new DateOnly(1900, 1, 1);
        var days = DateWindow.Backward(end, first, now);
        var b = Back(u, "books");
        var select = new SelectMenuBuilder().WithCustomId(Uid(u, "pastday." + book + ".0")).WithPlaceholder("Wybierz dzień ukończenia");
        foreach (var day in days.Reverse())
            select.AddOption((day == now ? "Dzisiaj — " : day == now.AddDays(-1) ? "Wczoraj — " : "") + day.ToString("dddd, d MMMM", Polish), DateKey(day));
        b.WithSelectMenu(select, row: 0);
        b.WithButton("◀ 2 tygodnie", Uid(u, "pastcalendar." + book + "." + DateKey(days[0].AddDays(-1))), ButtonStyle.Secondary, disabled: days[0] <= first, row: 1)
         .WithButton("2 tygodnie ▶", Uid(u, "pastcalendar." + book + "." + DateKey(days[^1].AddDays(DateWindow.Size))), ButtonStyle.Secondary, disabled: days[^1] >= now, row: 1);
        b.WithButton("◀ Rok", Uid(u, "pastcalendar." + book + "." + DateKey(days[^1].AddYears(-1))), ButtonStyle.Secondary, disabled: days[0] <= first, row: 2)
         .WithButton("Rok ▶", Uid(u, "pastcalendar." + book + "." + DateKey(days[^1].AddYears(1))), ButtonStyle.Secondary, disabled: days[^1] >= now, row: 2);
        await Update(c, "📅 Data ukończenia", $"{days[0]:dd.MM.yyyy} – {days[^1]:dd.MM.yyyy}", b);
    }
    private async Task DateForm(SocketMessageComponent c, SocketGuildUser u, string mode, string key)
    {
        CheckDateAccess(u, mode);
        var day = ParseDay(key);
        if (day < Today || day > Today.AddYears(1))
            throw new ArgumentException("Termin poza zakresem.");
        var m = new ModalBuilder().WithTitle(day.ToString("d MMMM yyyy", Polish)).WithCustomId(Mid(u, "date." + mode + "." + key));
        Clock(m, "hour", "minute");
        if (mode is "reminder" or "group")
        {
            m.AddTextInput("Treść przypomnienia", "tekst", TextInputStyle.Paragraph, maxLength: 500);
            Choice(m, "Powtarzanie", "cykl", [("Tylko raz", "raz"), ("Codziennie", "codziennie"), ("Co tydzień", "cotygodniowo"), ("Co miesiąc", "comiesiecznie")], false);
            if (mode == "group")
                m.AddSelectMenu("Kanał tekstowy", "kanal", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]);
        }
        else if (mode.StartsWith("reschedule-"))
        {
            var r = GetReminder(u, int.Parse(mode[11..]));
            m.AddTextInput("Treść przypomnienia", "tekst", TextInputStyle.Paragraph, value: r.Text, maxLength: 500);
        }
        else if (mode == "event")
        {
            m.AddTextInput("Nazwa spotkania", "nazwa", maxLength: 100);
            Choice(m, "Czas trwania", "minuty", [("30 minut", "30"), ("Godzina", "60"), ("1,5 godziny", "90"), ("2 godziny", "120"), ("3 godziny", "180"), ("4 godziny", "240")]);
            m.AddTextInput("Miejsce lub link", "miejsce", maxLength: 100);
        }
        else
            m.AddTextInput("Nazwa rundy", "nazwa", maxLength: 100, required: false);
        await c.RespondWithModalAsync(m.Build());
    }
    private async Task<bool> HandleUxAsync(SocketMessageComponent c, SocketGuildUser u, string[] p)
    {
        if (p[2] != "ux")
            return false;
        var a = p[3].Split('.');
        if (await HandleConnectedPostAsync(c, u, a))
            return true;
        if (await HandleArchiveAsync(c, u, a))
            return true;
        if (await HandleClubV2Async(c, u, a))
            return true;
        var value = c.Data.Values?.SingleOrDefault() ?? "";
        switch (a[0])
        {
            case "shelf":
                await BookList(c, u, value, 0);
                break;
            case "books":
                await BookList(c, u, a[1], int.Parse(a[2]));
                break;
            case "book":
                await BookDetail(c, u, int.Parse(value));
                break;
            case "librarysearch":
                await c.RespondWithModalAsync(new ModalBuilder().WithTitle("Szukaj w biblioteczce").WithCustomId(Mid(u, "librarysearch")).AddTextInput("Tytuł lub autor", "query", maxLength: 180).Build());
                break;
            case "bookdate":
                {
                    var bookId = int.Parse(a[1]);
                    await PastCalendar(c, u, bookId, Today);
                    break;
                }
            case "pastcalendar":
                await PastCalendar(c, u, int.Parse(a[1]), ParseDay(a[2]));
                break;
            case "pastday":
                {
                    int bookId = int.Parse(a[1]);
                    var day = ParseDay(value);
                    if (day > Today)
                        throw new ArgumentException("Data nie może być w przyszłości.");
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var result = await community.ExecutePanelAsync("books", new("status", new Dictionary<string, object?> { { "id", bookId }, { "status", "przeczytana" }, { "data", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } }), u);
                    var (embed, components) = await RenderBookDetail(u, bookId, result);
                    await Finish(c, embed, components);
                    break;
                }
            case "bookedit":
                {
                    var id = int.Parse(a[1]);
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    var x = await library.GetAsync(u.Id, id, timeout.Token) ?? throw new ArgumentException("Nie znaleziono książki.");
                    var action = Actions.Single(t => t.Module == "books" && t.Id == a[2]);
                    var m = new ModalBuilder().WithTitle(action.Label).WithCustomId(Mid(u, "book." + id + "." + a[2]));
                    foreach (var field in action.Fields.Where(f => f.Id != "id"))
                    {
                        if (field.Id == "strony")
                            m.AddTextInput(field.Label, "strony", value: (a[2] == "postep" ? x.Progress : x.Pages).ToString(), maxLength: 5);
                        else if (field.Id == "notatka")
                            m.AddTextInput("Notatka", "notatka", TextInputStyle.Paragraph, value: x.Note.Length == 0 ? null : x.Note, maxLength: 1000, required: false);
                        else
                            BuildField(m, action, field);
                    }
                    await c.RespondWithModalAsync(m.Build());
                    break;
                }
            case "bookdone":
                await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                var completed = await community.ExecutePanelAsync("books", new("status", new Dictionary<string, object?> { { "id", int.Parse(a[1]) }, { "status", "przeczytana" } }), u);
                var (be, bc) = await RenderBookDetail(u, int.Parse(a[1]), completed);
                await Finish(c, be, bc);
                break;
            case "bookremove":
                await Confirm(c, u, "books", "remove-" + a[1], "Usunąć książkę z biblioteczki?");
                break;
            case "reminders":
                await ReminderList(c, u, a[1] == "group", int.Parse(a[2]));
                break;
            case "reminder":
                await ReminderDetail(c, u, int.Parse(value));
                break;
            case "remdetail":
                await ReminderDetail(c, u, int.Parse(a[1]));
                break;
            case "remedit":
                {
                    var r = GetReminder(u, int.Parse(a[1]));
                    await c.RespondWithModalAsync(new ModalBuilder().WithTitle("Edytuj przypomnienie").WithCustomId(Mid(u, "remedit." + r.Id)).AddTextInput("Treść", "tekst", TextInputStyle.Paragraph, value: r.Text, maxLength: 500).Build());
                    break;
                }
            case "remdelay":
                {
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var r = GetReminder(u, int.Parse(a[1]));
                    await store.ChangeAsync(d => { int i = d.Reminders.FindIndex(x => x.Id == r.Id); if (i < 0) throw new ArgumentException("Przypomnienie zniknęło."); var old = d.Reminders[i]; d.Reminders[i] = CommunityRules.Reschedule(old, (old.Due > DateTimeOffset.UtcNow ? old.Due : DateTimeOffset.UtcNow).AddMinutes(15)); return true; });
                    await ReminderDetail(c, u, r.Id);
                    break;
                }
            case "rempause":
                {
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var r = GetReminder(u, int.Parse(a[1]));
                    await store.ChangeAsync(d => { int i = d.Reminders.FindIndex(x => x.Id == r.Id); if (i < 0) throw new ArgumentException("Przypomnienie zniknęło."); var old = d.Reminders[i]; if (old.Paused && old.Due <= DateTimeOffset.UtcNow) old = CommunityRules.NextReminder(old, DateTimeOffset.UtcNow) ?? CommunityRules.Reschedule(old, DateTimeOffset.UtcNow.AddMinutes(1)); d.Reminders[i] = old with { Paused = !old.Paused }; return true; });
                    await ReminderDetail(c, u, r.Id);
                    break;
                }
            case "remremove":
                var reminder = GetReminder(u, int.Parse(a[1]));
                await Confirm(c, u, ReminderRoute(reminder), "remove-" + a[1], "Usunąć przypomnienie na stałe? Bot nie wyśle już kolejnych powiadomień.");
                break;
            case "current":
                {
                    if (!ClubAdmin(u))
                        throw new ArgumentException("Brak uprawnień.");
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var book = await store.ChangeAuditedAsync(u.Id, "Wybrano lekturę", "klub", d => ClubLifecycle.SelectBook(d, int.Parse(value)));
                    await Result(c, u, "clubadmin", "Aktualna lektura: " + book.Title);
                    break;
                }
            case "proposal":
                await Confirm(c, u, "club", "withdraw-" + value, "Wycofać tę propozycję?");
                break;
            case "modlist":
                await ProposalList(c, u, int.Parse(a[1]), true);
                break;
            case "modproposal":
                if (!ClubAdmin(u))
                    throw new ArgumentException("Brak uprawnień.");
                await Confirm(c, u, "clubadmin", "moderate-" + value, "Usunąć propozycję z bieżącej rundy?");
                break;
            case "questions":
                await QuestionList(c, u, int.Parse(a[1]));
                break;
            case "question":
                {
                    if (!Admin(u))
                        throw new ArgumentException("Brak uprawnień.");
                    var question = store.Read(d => d.Questions[ValidateQuestion(d, value)]);
                    await Update(c, "Pytanie", question, Back(u, "daily").WithButton("Edytuj", Uid(u, "qedit." + value), row: 0).WithButton("Usuń", Uid(u, "qremove." + value), ButtonStyle.Danger, row: 0));
                    break;
                }
            case "qedit":
                {
                    if (!Admin(u))
                        throw new ArgumentException("Brak uprawnień.");
                    var q = store.Read(d => d.Questions[ValidateQuestion(d, a[1])]);
                    await c.RespondWithModalAsync(new ModalBuilder().WithTitle("Edytuj pytanie").WithCustomId(Mid(u, "qedit." + a[1])).AddTextInput("Pytanie", "tekst", TextInputStyle.Paragraph, value: q, maxLength: 500).Build());
                    break;
                }
            case "qremove":
                if (!Admin(u))
                    throw new ArgumentException("Brak uprawnień.");
                await Confirm(c, u, "daily", "qremove-" + a[1], "Usunąć pytanie?");
                break;
            case "calendar":
                await Calendar(c, u, a[1], ParseDay(a[2]));
                break;
            case "date":
                await DateForm(c, u, a[1], value);
                break;
            case "roundnone":
                if (!ClubAdmin(u) || a.Length != 2)
                    throw new ArgumentException("Otwórz panel ponownie.");
                await c.RespondWithModalAsync(new ModalBuilder().WithTitle("Nowe głosowanie").WithCustomId(Mid(u, "roundnone." + a[1])).AddTextInput("Nazwa rundy", "nazwa", maxLength: 100, required: false).Build());
                break;
            case "confirm":
                await Confirmed(c, u, a[1], a[2]);
                break;
            case "threadedit":
                await ThreadForm(c, u, ulong.Parse(a[1]));
                break;
            default:
                throw new ArgumentException("Nieznana operacja.");
        }
        return true;
    }
    private async Task Confirmed(SocketMessageComponent c, SocketGuildUser u, string route, string key)
    {
        if (route == "clubadmin" || route == "club" && (key is "reset" or "zamknij"))
        {
            if (!ClubAdmin(u))
                throw new ArgumentException("Brak uprawnień.");
        }
        else if (route is "daily" or "threads" or "reminderadmin")
        {
            if (!Admin(u))
                throw new ArgumentException("Brak uprawnień.");
        }
        await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
        string result;
        if (route == "daily" && key.StartsWith("qremove-"))
        {
            await store.ChangeAuditedAsync(u.Id, "Usunięto pytanie dnia", "pula", d => { d.Questions.RemoveAt(ValidateQuestion(d, key[8..])); d.NextQuestion = 0; return true; });
            result = "Usunięto pytanie.";
        }
        else if (route == "daily" && key == "teraz")
            result = await community.PublishDailyNowAsync(u);
        else
        {
            var args = new Dictionary<string, object?>();
            var action = key;
            if (key.StartsWith("remove-"))
            {
                var id = int.Parse(key[7..]);
                if (route is "reminders" or "reminderadmin")
                {
                    var r = GetReminder(u, id);
                    route = ReminderRoute(r);
                }
                args["id"] = id;
                action = route == "books" ? "usun" : "anuluj";
            }
            if (key.StartsWith("withdraw-"))
            {
                args["id"] = int.Parse(key[9..]);
                action = "wycofaj";
            }
            if (key.StartsWith("moderate-"))
            {
                args["id"] = int.Parse(key[9..]);
                action = "moderuj";
            }
            if (route == "clubadmin" && (key.StartsWith("reset-") || key.StartsWith("zamknij-")))
            {
                var split = key.IndexOf('-');
                action = key[..split];
                args["round"] = key[(split + 1)..];
            }
            result = await community.ExecutePanelAsync(Module(route), new(action, args), u);
        }
        var (e, components) = await Render(u, route, result);
        await Finish(c, e, components);
    }
    private SocketTextChannel ThreadChannel(SocketGuildUser u, ulong id)
    {
        if (!Admin(u))
            throw new ArgumentException("Brak uprawnień.");
        var ch = u.Guild.GetTextChannel(id);
        if (ch is null || ch.GetType() != typeof(SocketTextChannel) || !u.GetPermissions(ch).ViewChannel)
            throw new ArgumentException("Kanał niedostępny.");
        return ch;
    }
    private async Task ThreadForm(SocketMessageComponent c, SocketGuildUser u, ulong id)
    {
        var ch = ThreadChannel(u, id);
        var x = store.Read(d => d.Threads.GetValueOrDefault(id) ?? new ThreadSettings());
        var m = new ModalBuilder().WithTitle(Clip("Konfiguracja #" + ch.Name, 45)).WithCustomId(Mid(u, "threadsave." + id))
            .AddTextInput("Nazwa wątku", "nazwa", value: x.Template, maxLength: 100)
            .AddTextInput("Wiadomość powitalna", "powitanie", TextInputStyle.Paragraph, value: x.Welcome.Length == 0 ? null : x.Welcome, maxLength: 1500, required: false);
        Choice(m, "Archiwizacja", "minuty", [("Godzina", "60"), ("Doba", "1440"), ("Trzy dni", "4320"), ("Tydzień", "10080")]);
        await c.RespondWithModalAsync(m.Build());
    }
    private static Dictionary<string, object?> ModalValues(SocketModal modal) => modal.Data.Components.Select(c => (c.CustomId, Value: c.Values?.SingleOrDefault() ?? c.Value)).Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToDictionary(c => c.CustomId, c => (object?)c.Value!.Trim());
    private async Task<bool> HandleUxModalAsync(SocketModal m, SocketGuildUser u, string key)
    {
        if (!key.StartsWith("ux."))
            return false;
        var a = key[3..].Split('.');
        if (a[0] == "import")
        {
            await catalogUi.ImportFromPanelAsync(m);
            return true;
        }
        var values = ModalValues(m);
        string Get(string k) => values.GetValueOrDefault(k)?.ToString() ?? "";
        if (a[0] == "search")
        {
            await catalogUi.SearchFromPanelAsync(m, Get("query"), a[1] == "club" ? "klub" : "biblioteczka");
            return true;
        }
        string route, result;
        await InteractionTelemetry.ObserveAsync(m, m.DeferAsync());
        switch (a[0])
        {
            case "refsearch":
            case "refmanual":
                await ReferenceModalAsync(m, u, a, Get);
                return true;
            case "booklinkreference":
                if (a.Length != 2 || !int.TryParse(a[1], out var refBookId))
                    throw new ArgumentException("Otwórz aktualny panel.");
                var refBook = await library.GetAsync(u.Id, refBookId) ?? throw new ArgumentException("Książka niedostępna.");
                await new BookDiscussionService(store).LinkAsync(u, Get("url"), ConnectedBook.Create(refBook.Title, refBook.Author, refBook.Isbn));
                var (refEmbed, refComponents) = await RenderBookDetail(u, refBookId, "Zapisano powiązanie.");
                await Finish(m, refEmbed, refComponents);
                return true;
            case "discussionsearch":
                await SearchDiscussionsAsync(m, u, Get("query"), Get("creator"));
                return true;
            case "connectpost":
                await ConnectPostModalAsync(m, u, a, Get);
                return true;
            case "archiveedit":
                await EditArchiveModalAsync(m, u, a, Get);
                return true;
            case "book":
                route = "books";
                values["id"] = int.Parse(a[1]);
                if (a[2] == "ocena" && !values.ContainsKey("notatka"))
                    values["notatka"] = "";
                result = await community.ExecutePanelAsync(route, new(a[2], values), u);
                var (bookEmbed, bookComponents) = await RenderBookDetail(u, int.Parse(a[1]), result);
                await Finish(m, bookEmbed, bookComponents);
                return true;
            case "librarysearch":
                {
                    var q = Get("query");
                    if (q.Length == 0)
                        throw new ArgumentException("Wpisz tytuł lub autora.");
                    foreach (var item in _librarySearches)
                        if (item.Value.Expires <= DateTimeOffset.UtcNow || item.Value.Owner == u.Id)
                            _librarySearches.TryRemove(item.Key, out _);
                    if (_librarySearches.Count >= 500)
                        throw new ArgumentException("Za dużo aktywnych wyszukiwań.");
                    var token = Guid.NewGuid().ToString("N");
                    _librarySearches[token] = new(u.Id, q, DateTimeOffset.UtcNow.AddMinutes(15));
                    var (searchEmbed, searchComponents) = await LibraryPage(u, "q-" + token, 0);
                    await Finish(m, searchEmbed, searchComponents);
                    return true;
                }
            case "remedit":
                var r = GetReminder(u, int.Parse(a[1]));
                route = ReminderRoute(r);
                if (Get("tekst").Length == 0)
                    throw new ArgumentException("Treść nie może być pusta.");
                await store.ChangeAsync(d => { var i = d.Reminders.FindIndex(x => x.Id == r.Id); if (i < 0) throw new ArgumentException("Przypomnienie zniknęło."); d.Reminders[i] = d.Reminders[i] with { Text = Get("tekst") }; return true; });
                result = "Zmieniono treść.";
                break;
            case "qedit":
                route = "daily";
                if (!Admin(u) || Get("tekst").Length == 0)
                    throw new ArgumentException("Brak uprawnień lub puste pytanie.");
                await store.ChangeAuditedAsync(u.Id, "Edytowano pytanie dnia", "pula", d => { d.Questions[ValidateQuestion(d, a[1])] = Get("tekst"); return true; });
                result = "Zmieniono pytanie.";
                break;
            case "date":
                {
                    var mode = a[1];
                    route = DateRoute(u, mode);
                    CheckDateAccess(u, mode);
                    var date = ParseDay(a[2]).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + Get("hour") + ":" + Get("minute");
                    if (mode.StartsWith("reschedule-"))
                    {
                        var old = GetReminder(u, int.Parse(mode[11..]));
                        if (!CommunityRules.TryLocalDate(date, Warsaw, out var due) || due <= DateTimeOffset.UtcNow || Get("tekst").Length == 0)
                            throw new ArgumentException("Wybierz przyszły termin i podaj treść.");
                        await store.ChangeAsync(d => { var i = d.Reminders.FindIndex(x => x.Id == old.Id); if (i < 0) throw new ArgumentException("Przypomnienie zniknęło."); d.Reminders[i] = CommunityRules.Reschedule(d.Reminders[i], due) with { Text = Get("tekst") }; return true; });
                        result = "Zmieniono termin.";
                        break;
                    }
                    var isRound = mode.StartsWith("round-");
                    if (isRound)
                        values["round"] = mode[6..];
                    values[mode == "event" ? "start" : isRound ? "koniec" : "data"] = date;
                    result = await community.ExecutePanelAsync(Module(route), new(isRound ? "otworz" : mode switch
                    {
                        "event" => "wydarzenie",
                        "group" => "termin-grupowy",
                        _ => "termin"
                    }, values), u);
                    break;
                }
            case "roundnone":
                route = "clubadmin";
                if (!ClubAdmin(u) || a.Length != 2)
                    throw new ArgumentException("Otwórz panel ponownie.");
                values["round"] = a[1];
                result = await community.ExecutePanelAsync(Module(route), new("otworz", values), u);
                break;
            case "thread":
                {
                    route = "threads";
                    var ch = ThreadChannel(u, ulong.Parse(Get("kanal")));
                    if (a[1] == "settings")
                    {
                        await Finish(m, EmbedFor("Konfiguracja kanału", $"<#{ch.Id}>"), PanelRows.Build(Back(u, "threads").WithButton("Edytuj ustawienia", Uid(u, "threadedit." + ch.Id))));
                        return true;
                    }
                    bool enabled = a[1] == "enable";
                    if (enabled)
                    {
                        var perms = ch.Guild.CurrentUser.GetPermissions(ch);
                        if (!perms.ViewChannel || !perms.CreatePublicThreads || !perms.SendMessages || !perms.ReadMessageHistory)
                            throw new ArgumentException("Bot potrzebuje View Channel, Create Public Threads, Send Messages i Read Message History.");
                    }
                    var changed = await channels.SetAsync(ch.Id, enabled, actor: u.Id);
                    if (changed && !channels.HasSharedStorage)
                        await store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, u.Id, enabled ? "Włączono automatyczne wątki" : "Wyłączono automatyczne wątki", ch.Id.ToString()); return true; });
                    result = enabled ? "Włączono wątki." : "Wyłączono wątki.";
                    break;
                }
            case "threadsave":
                {
                    route = "threads";
                    var ch = ThreadChannel(u, ulong.Parse(a[1]));
                    var minutes = int.Parse(Get("minuty"));
                    if (!CommunityRules.ValidArchive(minutes) || Get("nazwa").Length == 0)
                        throw new ArgumentException("Nieprawidłowe ustawienia.");
                    if (Get("powitanie").Length > 0 && !ch.Guild.CurrentUser.GetPermissions(ch).SendMessagesInThreads)
                        throw new ArgumentException("Bot potrzebuje Send Messages in Threads.");
                    await store.ChangeAuditedAsync(u.Id, "Ustawienia wątków", ch.Id.ToString(), d => d.Threads[ch.Id] = new ThreadSettings(Get("nazwa"), minutes, Get("powitanie")));
                    result = "Zapisano ustawienia. Przykład: " + CommunityRules.ThreadName(Get("nazwa"), u.Username, ch.Name);
                    break;
                }
            default:
                throw new ArgumentException("Nieznany formularz.");
        }
        var (e, components) = await Render(u, route, result);
        await Finish(m, e, components);
        return true;
    }
}
