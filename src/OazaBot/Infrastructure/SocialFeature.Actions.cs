using Discord;
using Discord.WebSocket;
using OazaBot.Features.ReaderProfiles;
using OazaBot.Features.ReadingEvents;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    public async Task HandleAsync(SocketMessageComponent c)
    {
        try
        {
            var u = Authorize(c);
            var parts = c.Data.CustomId.Split(':');
            if (parts.Length != 3 || parts[1] != u.Id.ToString())
                throw new ArgumentException("To nie Twój panel.");
            var a = parts[2].Split('.');
            var v = a[0] == "nextpick" ? "" : c.Data.Values?.SingleOrDefault() ?? "";
            if (a[0] == "close")
            {
                await Ack(c);
                await c.DeleteOriginalResponseAsync();
                return;
            }
            Require(u, a);
            switch (a[0])
            {
                case "cardedit":
                    {
                        if (!_readerProfiles.CanEditCard(u))
                            throw new ArgumentException("Wizytówki są wyłączone.");
                        var p = store.ReadProfile(u.Id);
                        await c.RespondWithModalAsync(Modal(u, "cardedit", "Wizytówka (widoczność jak profil)")
                            .AddTextInput("O mnie", "bio", TextInputStyle.Paragraph, value: p.Bio.Length == 0 ? null : p.Bio, maxLength: 300, required: false)
                            .AddTextInput("Gatunki i zainteresowania", "interests", value: p.Interests.Length == 0 ? null : p.Interests, maxLength: 200, required: false)
                            .AddTextInput("Ulubione książki (maks. 5, po jednej w linii)", "favorites", TextInputStyle.Paragraph, value: p.Favorites.Length == 0 ? null : p.Favorites, maxLength: 504, required: false).Build());
                        return;
                    }
                case "bio":
                    {
                        var bio = store.ReadProfile(u.Id).Bio;
                        await c.RespondWithModalAsync(Modal(u, "bio", "Opis profilu").AddTextInput("O mnie", "bio", TextInputStyle.Paragraph, value: bio.Length == 0 ? null : bio, maxLength: 300, required: false).Build());
                        return;
                    }
                case "reader":
                    await c.RespondWithModalAsync(Modal(u, "reader", "Wybierz czytelnika").AddSelectMenu("Czytelnik", "user", type: ComponentType.UserSelect).Build());
                    return;
                case "pickbook" when a[1] == "buddy":
                    FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
                    await c.RespondWithModalAsync(Modal(u, "buddycreate." + Num(v), "Publiczna wspólna lektura").AddSelectMenu("Kanał dyskusji", "channel", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]).Build());
                    return;
                case "watch":
                    {
                        RequireAdmin(u);
                        var m = Modal(u, "watch", "Powiadomienia o konkursach").AddSelectMenu("Kanał ogłoszeń", "channel", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]);
                        Choice(m, "Rodzaj konkursu", "filter", new[] { ("Wszystkie", "all"), ("Proza", "Proza"), ("Poezja", "Poezja"), ("Inne", "Inne") });
                        await c.RespondWithModalAsync(m.Build());
                        return;
                    }
                case "sessioncreate":
                    await OpenSessionForm(c, u);
                    return;
                case "boardtemplate":
                    await OpenBingoTemplate(c, u, v);
                    return;
                case "boardcreate":
                    {
                        RequireAdmin(u);
                        var m = Modal(u, "boardcreate", "Kreator bingo").AddTextInput("Nazwa planszy", "name", maxLength: 100).AddTextInput("9 lub 25 kategorii (po jednej wierszem)", "cells", TextInputStyle.Paragraph, maxLength: 2100);
                        Choice(m, "Początek", "start", new[] { ("Dzisiaj", "today"), ("Jutro", "tomorrow"), ("Początek miesiąca", "month"), ("Początek roku", "year") });
                        Choice(m, "Czas trwania od startu", "days", new[] { ("Miesiąc", "30"), ("Kwartał", "90"), ("Pół roku", "180"), ("Rok", "365") });
                        await c.RespondWithModalAsync(m.Build());
                        return;
                    }
                case "challengeadvanced":
                    await OpenAdvancedChallenge(c, u);
                    return;
                case "challengecreate":
                    {
                        var m = Modal(u, "challengecreate", "Nowe wyzwanie").AddTextInput("Nazwa", "name", maxLength: 100);
                        Choice(m, "Uczestnictwo", "group", new[] { ("Tylko dla mnie", "0"), ("Wspólny cel serwera", "1") });
                        Choice(m, "Jednostka", "unit", new[] { ("Książki", "books"), ("Strony", "pages") });
                        m.AddTextInput("Liczba do osiągnięcia", "target", maxLength: 7, placeholder: "np. 20");
                        Choice(m, "Czas trwania od dzisiaj", "days", new[] { ("Tydzień", "7"), ("Miesiąc", "30"), ("Kwartał", "90"), ("Rok", "365") });
                        await c.RespondWithModalAsync(m.Build());
                        return;
                    }
            }
            await Ack(c);
            switch (a[0])
            {
                case "privacysettings":
                    await _readerProfiles.ProfileSettings(c, u);
                    break;
                case "home":
                case "tools":
                case "activities":
                case "writers":
                case "places":
                case "profile":
                case "buddy":
                case "bingo":
                case "challenge":
                case "contest":
                case "stats":
                case "tbr":
                    await Render(c, u, a[0]);
                    break;
                case "privacy":
                    {
                        if (a.Length != 3 || a[2] is not ("0" or "1") || a[1] is not ("profile" or "library" or "stats"))
                            throw new ArgumentException("Nieprawidłowa zgoda.");
                        await store.ChangeSocialAsync(d =>
                        {
                            var p = SocialRules.Profile(d.Social, u.Id);
                            var enabled = a[2] == "1";
                            if (enabled)
                            {
                                FeatureAccessService.Require(d.Access, a[1] == "stats" ? Feature.CommunityStatistics : Feature.ReaderProfile, (IGuildUser)u);
                                if (a[1] == "library")
                                {
                                    FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)u);
                                    if (!p.ShareProfile)
                                        throw new ArgumentException("Najpierw udostępnij profil.");
                                }
                            }
                            SocialRules.SetProfile(d.Social, u.Id, a[1] switch
                            {
                                "profile" => p with { ShareProfile = enabled },
                                "library" => p with { ShareLibrary = enabled },
                                "stats" => p with { ShareStats = enabled },
                                _ => throw new ArgumentException("Nieznana zgoda.")
                            });
                            return true;
                        });
                        await _readerProfiles.ProfileSettings(c, u);
                        break;
                    }
                case "readerpage":
                    await _readerProfiles.Reader(c, u, UserId(a[1]), Num(a[2]));
                    break;
                case "common":
                    await _commonReadings.CommonReadings(c, u, Num(a[1]));
                    break;
                case "commonreader":
                    await _commonReadings.CommonReader(c, u, UserId(v), 0);
                    break;
                case "commonpage":
                    await _commonReadings.CommonReader(c, u, UserId(a[1]), Num(a[2]));
                    break;
                case "commonconsent":
                    {
                        if (a.Length != 2 || a[1] is not ("0" or "1"))
                            throw new ArgumentException("Nieprawidłowa zgoda.");
                        await store.ChangeSocialAsync(d =>
                        {
                            var p = SocialRules.Profile(d.Social, u.Id);
                            if (a[1] == "1" && (!d.Integrations.Club.CommonReadingDiscovery || !p.ShareProfile || !p.ShareLibrary || !FeatureAccessService.Evaluate(d.Access, Feature.ReaderProfile, (IGuildUser)u).Allowed || !FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)u).Allowed))
                                throw new ArgumentException("Najpierw udostępnij profil i półki oraz sprawdź dostęp.");
                            SocialRules.SetProfile(d.Social, u.Id, p with
                            {
                                ShareCommonReadings = a[1] == "1"
                            });
                            return true;
                        });
                        if (store.ReadIntegrations().Club.CommonReadingDiscovery && FeatureAccessService.Evaluate(store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)u).Allowed)
                            await _commonReadings.CommonReadings(c, u, 0);
                        else
                            await _readerProfiles.ProfileSettings(c, u);
                        break;
                    }
                case "directory":
                    await _readerProfiles.ReaderDirectory(c, u, Num(a[1]));
                    break;
                case "directoryread":
                    await _readerProfiles.OpenDirectoryReader(c, u, UserId(v));
                    break;
                case "directorypage":
                    if (!_readerProfiles.DirectoryAvailable(u, UserId(a[1])))
                        throw new ArgumentException("Czytelnik niedostępny.");
                    await _readerProfiles.Reader(c, u, UserId(a[1]), Num(a[2]), true);
                    break;
                case "directoryconsent":
                    {
                        if (a.Length != 2 || a[1] is not ("0" or "1"))
                            throw new ArgumentException("Nieprawidłowa zgoda.");
                        await store.ChangeSocialAsync(d =>
                        {
                            var p = SocialRules.Profile(d.Social, u.Id);
                            if (a[1] == "1" && (!d.Integrations.Club.ReaderDirectory || !p.ShareProfile || !FeatureAccessService.Evaluate(d.Access, Feature.ReaderProfile, (IGuildUser)u).Allowed))
                                throw new ArgumentException("Najpierw udostępnij profil i sprawdź ustawienia katalogu.");
                            SocialRules.SetProfile(d.Social, u.Id, p with
                            {
                                ListInDirectory = a[1] == "1"
                            });
                            return true;
                        });
                        if (store.ReadIntegrations().Club.ReaderDirectory && FeatureAccessService.Evaluate(store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)u).Allowed)
                            await _readerProfiles.ReaderDirectory(c, u, 0);
                        else
                            await _readerProfiles.ProfileSettings(c, u);
                        break;
                    }
                case "erase":
                case "eraseyes":
                    await Show(c, "Prywatność", "Usuwanie danych przeniesiono do /prywatnosc.", Back(u, "profile").WithButton("Moje dane", $"privacy:{u.Id}:home"));
                    break;
                case "buddypage":
                    await Buddies(c, u, Num(a[1]));
                    break;
                case "buddycreate":
                    await PickBook(c, u, "buddy", 0, 0, 0);
                    break;
                case "buddyselect":
                    await BuddyDetail(c, u, Num(v));
                    break;
                case "buddyjoin":
                case "buddyleave":
                    {
                        int id = Num(a[1]);
                        var g = store.ReadSocial(d => SocialRules.Buddy(d.Social, id));
                        Channel(u, g.Channel);
                        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); if (a[0] == "buddyjoin") SocialRules.JoinBuddy(d.Social, id, u.Id); else d.Social.BuddyMembers.RemoveAll(x => x.Group == id && x.User == u.Id); return true; });
                        await BuddyDetail(c, u, id);
                        break;
                    }
                case "buddyprogress":
                    {
                        int id = Num(a[1]);
                        Channel(u, store.ReadSocial(d => SocialRules.Buddy(d.Social, id)).Channel);
                        var b = Back(u, "buddy");
                        Select(b, u, "progressvalue." + id, "Postęp", Enumerable.Range(0, 21).Select(n => ($"{n * 5}%", (n * 5).ToString(), (string?)null)));
                        await Show(c, "Postęp lektury", "Wybierz procent ukończenia. Pozostali uczestnicy zobaczą tę wartość.", b);
                        break;
                    }
                case "progressvalue":
                    {
                        int id = Num(a[1]);
                        Channel(u, store.ReadSocial(d => SocialRules.Buddy(d.Social, id)).Channel);
                        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); SocialRules.SetProgress(d.Social, id, u.Id, Num(v)); return true; });
                        await BuddyDetail(c, u, id);
                        break;
                    }
                case "buddythread":
                    await CreateThread(c, u, Num(a[1]));
                    break;
                case "boardtemplates":
                    await BingoTemplates(c, u);
                    break;
                case "bingofilter":
                    await Boards(c, u, 0, v);
                    break;
                case "bingofilterpage":
                    await Boards(c, u, Num(a[2]), a[1]);
                    break;
                case "bingopage":
                    await Boards(c, u, Num(a[1]));
                    break;
                case "boardselect":
                    await BoardDetail(c, u, Num(v));
                    break;
                case "board":
                    await BoardDetail(c, u, Num(a[1]));
                    break;
                case "cell":
                    await PickBook(c, u, "bingo", Num(a[1]), Num(v), 0);
                    break;
                case "pick":
                    await PickBook(c, u, a[1], Num(a[2]), Num(a[3]), Num(a[4]));
                    break;
                case "pickbook":
                    {
                        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
                        var book = await library.GetAsync(u.Id, Num(v)) ?? throw new ArgumentException("Książka nie istnieje.");
                        int board = Num(a[2]);
                        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)u); FeatureAccessService.Require(d.Access, Feature.Bingo, (IGuildUser)u); SocialRules.Assign(d.Social, board, u.Id, Num(a[3]), book, Today); return true; });
                        await BoardDetail(c, u, board);
                        break;
                    }
                case "clearcell":
                    {
                        int id = Num(a[1]);
                        await store.ChangeSocialAsync(d => { SocialRules.Board(d.Social, id); return d.Social.BingoEntries.RemoveAll(e => e.Board == id && e.Owner == u.Id && e.Cell == Num(v)); });
                        await BoardDetail(c, u, id);
                        break;
                    }
                case "graphic":
                    {
                        int id = Num(a[1]);
                        var (board, entries) = store.ReadBingo(id, u.Id);
                        var bytes = await graphics.BuildAsync(board, entries);
                        using var stream = new MemoryStream(bytes);
                        await c.FollowupWithFileAsync(stream, "bingo-oaza.svg", text: "Twoja prywatna plansza SVG (otwórz w przeglądarce).", ephemeral: true, allowedMentions: AllowedMentions.None);
                        await BoardDetail(c, u, id);
                        break;
                    }
                case "challengepage":
                    await Challenges(c, u, Num(a[1]));
                    break;
                case "challengefilter":
                    await Challenges(c, u, 0, v);
                    break;
                case "challengefilterpage":
                    await Challenges(c, u, Num(a[2]), a[1]);
                    break;
                case "challengeselect":
                    await ChallengeDetail(c, u, Num(v));
                    break;
                case "challengejoin":
                case "challengeleave":
                    {
                        int id = Num(a[1]);
                        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.Challenges, (IGuildUser)u); if (a[0] == "challengejoin") SocialRules.JoinChallenge(d.Social, id, u.Id, Today); else { var ch = SocialRules.Challenge(d.Social, id, u.Id); if (!ch.Group) throw new ArgumentException("To prywatne wyzwanie."); d.Social.ChallengeMembers.RemoveAll(x => x.Challenge == id && x.User == u.Id); } return true; });
                        await ChallengeDetail(c, u, id);
                        break;
                    }
                case "stat":
                    await Stats(c, u, a[1]);
                    break;
                case "trendsmenu":
                    await _readingTrends.ReadingTrendsMenu(c, u);
                    break;
                case "trends":
                    await _readingTrends.ReadingTrends(c, u, a[1]);
                    break;
                case "trendconsent":
                    {
                        if (a.Length != 2 || a[1] is not ("0" or "1"))
                            throw new ArgumentException("Nieprawidłowa zgoda.");
                        await store.ChangeSocialAsync(d =>
                        {
                            var p = SocialRules.Profile(d.Social, u.Id);
                            if (a[1] == "1" && (!d.Integrations.Club.ReadingTrends || !p.ShareStats || !FeatureAccessService.Evaluate(d.Access, Feature.CommunityStatistics, (IGuildUser)u).Allowed))
                                throw new ArgumentException("Najpierw włącz udział w statystykach.");
                            SocialRules.SetProfile(d.Social, u.Id, p with
                            {
                                ShareReadingTrends = a[1] == "1"
                            });
                            return true;
                        });
                        if (store.ReadIntegrations().Club.ReadingTrends && FeatureAccessService.Evaluate(store.ReadAccess(), Feature.CommunityStatistics, (IGuildUser)u).Allowed)
                            await _readingTrends.ReadingTrendsMenu(c, u);
                        else
                            await _readerProfiles.ProfileSettings(c, u);
                        break;
                    }
                case "events":
                    await ReadingEventHome(c, u);
                    break;
                case "sessions":
                    await ReadingSessions(c, u, Num(a[1]));
                    break;
                case "sessionopen":
                    await SessionDetail(c, u, v);
                    break;
                case "sessionrem":
                case "sessionunrem":
                    await SessionReminder(c, u, a[1], a[0] == "sessionunrem");
                    break;
                case "sessionconfirm":
                    {
                        RequireAdmin(u);
                        var s = store.ReadIntegrations();
                        var r = ReadingEventRules.Session(s, a[2]);
                        if (!SessionAccess(u, s, r) || a[1] is not ("cancel" or "delete"))
                            throw new ArgumentException("Termin niedostępny.");
                        await Show(c, "Potwierdź zmianę", "Odwołanie lub usunięcie terminu usuwa oczekujące przypomnienia utworzone dla tej Czytanki. Nie usuwa wiadomości z Discorda.", Back(u, "sessions.0").WithButton("Potwierdź", Id(u, "sessionchange." + a[1] + "." + a[2]), ButtonStyle.Danger, row: 0));
                        break;
                    }
                case "sessionchange":
                    if (a[1] is not ("cancel" or "delete"))
                        throw new ArgumentException("Nieznana operacja.");
                    await ChangeSession(c, u, a[2], a[1] == "delete");
                    break;
                case "journal":
                    await JournalHome(c, u);
                    break;
                case "journalbooks":
                    await JournalPick(c, u, "book", Num(a[1]));
                    break;
                case "journalgoals":
                    await JournalPick(c, u, "goal", Num(a[1]));
                    break;
                case "journalpick":
                    await JournalPreview(c, u, a[1], Num(v));
                    break;
                case "jpub":
                    await JournalPublish(c, u, a[1], Num(a[2]), UserId(a[3]), a[4]);
                    break;
                case "chronicle":
                    await Chronicle(c, u, a[1]);
                    break;
                case "nextlist":
                    await NextReadHome(c, u, Num(a[1]));
                    break;
                case "nextcreate":
                    await NextReadCreate(c, u, Num(a[1]));
                    break;
                case "nextpick":
                    await NextReadSave(c, u, UserId(a[1]));
                    break;
                case "nextopen":
                    await NextReadDetail(c, u, Num(v));
                    break;
                case "nextvote":
                    await NextReadChange(c, u, Num(a[1]), "vote", Num(v));
                    break;
                case "nextwithdraw":
                    await NextReadChange(c, u, Num(a[1]), "vote");
                    break;
                case "nextclose":
                    await NextReadChange(c, u, Num(a[1]), "close");
                    break;
                case "nextdelete":
                    {
                        RequirePoll(u, store.ReadSocial(x => x), Num(a[1]), true);
                        await Show(c, "Usuń głosowanie", "Usunąć kandydatów i wszystkie głosy? Tej operacji nie można cofnąć.", Back(u, "nextlist.0").WithButton("Usuń", Id(u, "nextdeleteyes." + a[1]), ButtonStyle.Danger, row: 0));
                        break;
                    }
                case "nextdeleteyes":
                    await NextReadChange(c, u, Num(a[1]), "delete");
                    break;
                case "nextstart":
                    await NextReadStart(c, u, Num(a[1]), Num(v));
                    break;
                case "reroll":
                    await Tbr(c, u, Num(a[1]));
                    break;
                case "startbook":
                    FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
                    await library.ChangeAsync(u.Id, d => { int k = d.Books.FindIndex(x => x.Id == Num(a[1]) && x.Status == "planowana"); if (k < 0) throw new ArgumentException("Książka nie jest już na TBR."); d.Books[k] = d.Books[k] with { Status = "czytana", Progress = 0 }; return true; });
                    await Show(c, "📚 Miłego czytania!", "Książka przeniesiona na półkę Czytam.", Back(u));
                    break;
                case "unwatch":
                    RequireAdmin(u);
                    await store.ChangeAuditedAsync(u.Id, "Wyłączono ogłoszenia konkursów", "konkursy", d => { d.Social.ContestWatch = null; return true; }, social: true);
                    await Contests(c, u, "all", 0);
                    break;
                case "contestfilter":
                    await Contests(c, u, v, 0);
                    break;
                case "contestpage":
                    await Contests(c, u, a[1], Num(a[2]));
                    break;
                case "contestselect":
                    await ContestDetail(c, u, v);
                    break;
                case "contestrem":
                    {
                        FeatureAccessService.Require(store.ReadAccess(), Feature.Reminders, (IGuildUser)u);
                        var f = await contests.GetAsync();
                        var contest = f.Entries.FirstOrDefault(x => x.Id == a[1]) ?? throw new ArgumentException("Konkurs niedostępny.");
                        int days = Num(v);
                        if (days is not (1 or 3 or 7))
                            throw new ArgumentException("Nieprawidłowy termin.");
                        var local = contest.Deadline.AddDays(-days).ToDateTime(new TimeOnly(9, 0));
                        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
                        var due = new DateTimeOffset(local, zone.GetUtcOffset(local));
                        if (due <= DateTimeOffset.UtcNow)
                            throw new ArgumentException("Ten termin przypomnienia już minął.");
                        await store.ChangeAsync(d => { FeatureAccessService.Require(d.Access, Feature.LiteraryContests, (IGuildUser)u); FeatureAccessService.Require(d.Access, Feature.Reminders, (IGuildUser)u); var message = "Konkurs: " + contest.Title + " • termin " + Day(contest.Deadline); if (d.Reminders.Any(r => r.Owner == u.Id && r.Channel == 0 && r.Due == due && r.Text == message)) return 0; return CommunityRules.AddReminder(d, u.Id, 0, due, message); });
                        await Show(c, "🔔 Przypomnienie ustawione", $"Otrzymasz DM <t:{due.ToUnixTimeSeconds()}:F>.", Back(u, "contest"));
                        break;
                    }
                case "confirm":
                    await Show(c, "Potwierdź", "Zakończyć? Uczestnicy nie będą mogli dodawać nowych wpisów.", Back(u).WithButton("Zakończ", Id(u, "confirmed." + a[1] + "." + a[2]), ButtonStyle.Danger));
                    break;
                case "confirmed":
                    await Close(c, u, a[1], Num(a[2]));
                    break;
                default:
                    throw new ArgumentException("Nieznana operacja.");
            }
        }
        catch (Exception e) { await Error(c, e); }
    }
    public async Task HandleModalAsync(SocketModal m)
    {
        try
        {
            var u = Authorize(m);
            var p = m.Data.CustomId.Split(':');
            if (p.Length != 3 || p[1] != u.Id.ToString())
                throw new ArgumentException("To nie Twój formularz.");
            var a = p[2].Split('.');
            Require(u, a);
            string Get(string k) => m.Data.Components.FirstOrDefault(c => c.CustomId == k) is { } c ? (c.Values?.SingleOrDefault() ?? c.Value ?? "").Trim() : "";
            await Ack(m);
            switch (a[0])
            {
                case "cardedit":
                    await store.ChangeSocialAsync(d =>
                    {
                        if (!d.Integrations.Club.ReaderCards || !FeatureAccessService.Evaluate(d.Access, Feature.ReaderProfile, (IGuildUser)u).Allowed)
                            throw new ArgumentException("Wizytówki są wyłączone.");
                        SocialRules.SetProfile(d.Social, u.Id, ReaderCardRules.Edit(SocialRules.Profile(d.Social, u.Id), Get("bio"), Get("interests"), Get("favorites")));
                        return true;
                    });
                    await _readerProfiles.Profile(m, u);
                    break;
                case "bio":
                    await store.ChangeSocialAsync(d => { SocialRules.SetProfile(d.Social, u.Id, SocialRules.Profile(d.Social, u.Id) with { Bio = Get("bio") }); return true; });
                    await _readerProfiles.Profile(m, u);
                    break;
                case "reader":
                    await _readerProfiles.Reader(m, u, UserId(Get("user")), 0);
                    break;
                case "watch":
                    await ConfigureContestWatch(m, u, UserId(Get("channel")), Get("filter"));
                    break;
                case "buddycreate":
                    {
                        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
                        var book = await library.GetAsync(u.Id, Num(a[1])) ?? throw new ArgumentException("Książka nie istnieje.");
                        var ch = Channel(u, UserId(Get("channel")), true);
                        var id = await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)u); FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); Channel(u, ch.Id, true); return SocialRules.CreateBuddy(d, u.Id, book, ch.Id); });
                        await BuddyDetail(m, u, id);
                        break;
                    }
                case "sessioncreate":
                    await SaveSession(m, u, Get("title"), Get("start"));
                    break;
                case "boardadvanced":
                    await SaveAdvancedBoard(m, u, Get);
                    break;
                case "boardcreate":
                    {
                        RequireAdmin(u);
                        int days = Num(Get("days"));
                        if (days is not (30 or 90 or 180 or 365) || Get("name").Length == 0)
                            throw new ArgumentException("Nieprawidłowa plansza.");
                        var start = Get("start") switch
                        {
                            "today" => Today,
                            "tomorrow" => Today.AddDays(1),
                            "month" => new DateOnly(Today.Year, Today.Month, 1),
                            "year" => new DateOnly(Today.Year, 1, 1),
                            _ => throw new ArgumentException("Nieprawidłowy początek.")
                        };
                        var id = await store.ChangeAuditedAsync(u.Id, "Utworzono bingo", "plansza", d => SocialRules.CreateBoard(d, Get("name"), Get("cells"), start, start.AddDays(days - 1)), social: true);
                        await BoardDetail(m, u, id);
                        break;
                    }
                case "challengeadvanced":
                    await CreateAdvancedChallenge(m, u, Get);
                    break;
                case "challengecreate":
                    {
                        int days = Num(Get("days"));
                        if (days is not (7 or 30 or 90 or 365) || Get("name").Length == 0)
                            throw new ArgumentException("Nieprawidłowe wyzwanie.");
                        var id = await store.ChangeSocialAsync(d => SocialRules.CreateChallenge(d, u.Id, Get("name"), Get("group") == "1", Get("unit") == "pages", Num(Get("target")), Today, Today.AddDays(days - 1)));
                        await ChallengeDetail(m, u, id);
                        break;
                    }
                default:
                    throw new ArgumentException("Nieznany formularz.");
            }
        }
        catch (Exception e) { await Error(m, e); }
    }
}
