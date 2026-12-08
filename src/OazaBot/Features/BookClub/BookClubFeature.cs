using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Features.BookClub.Publication;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

// Owns the guild's shared publisher instances, command handling and worker entry point.
internal sealed class BookClubFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store,
    ILogger logger, PersonalOperationGate? operations, ErasureLedger? ledger)
{
    private readonly ClubCardPublisher _clubCards = new(store, settings.GuildId);
    private readonly ClubEventPublisher _clubEvents = new(store, settings.GuildId);
    private readonly ClubNoticePublisher _clubNotices = new(store, settings.GuildId);
    internal ClubArchivePublisher ArchivePublisher { get; } = new(store, settings.GuildId);
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    private void ClubAdmin(SocketGuildUser user)
    {
        if (!FeatureAccessService.CanManageClub(store, user))
            throw new ArgumentException("Wymagana rola organizatora klubu.");
    }
    public async Task<string> ExecuteAsync(ActionArgs sub, SocketGuildUser user)
    {
        switch (sub.Name)
        {
            case "lista":
                return store.Read(d => { var hidden = d.VotingOpen && d.HideLiveResults && !user.GuildPermissions.ManageGuild; return ClubLifecycle.Label(ClubLifecycle.Phase(d)) + "\n" + string.Join("\n", (hidden ? d.Proposals.OrderBy(p => p.Id) : d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v => v == p.Id))).Select(p => $"#{p.Id} {p.Title} — {p.Author}" + (hidden ? "" : $": {d.Votes.Values.Count(v => v == p.Id)} gł."))); });
            case "proponuj":
                return await store.ChangeAsync(d =>
                {
                    var title = sub.RequiredText("tytul", 180);
                    var author = sub.RequiredText("autor", 120);
                    ClubLifecycle.RequireProposal(d, user.Id, title, author);
                    int id = d.NextId++;
                    d.Proposals.Add(new Proposal(id, user.Id, title, author));
                    return $"Dodano propozycję #{id}.";
                });
            case "glosuj":
                return await store.ChangeAsync(d => CommunityRules.Vote(d, user.Id, sub.IntValue("id"))) ? "Zapisano Twój głos." : "Głosowanie zamknięte lub brak propozycji.";
            case "otworz":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Otwarcie głosowania", "klub", d =>
                {
                    if (d.Proposals.Count < 2)
                        throw new ArgumentException("Potrzeba co najmniej dwóch propozycji.");
                    if (d.VotingOpen)
                        return "Głosowanie już otwarte.";
                    ClubLifecycle.CheckRound(d, sub.StringValue("round"));
                    ClubLifecycle.Open(d, sub.StringValue("nazwa").Length == 0 ? "Klub książki" : sub.RequiredText("nazwa", 100), sub.StringValue("koniec").Length == 0 ? null : CommunityRules.RequireFutureDate(sub.StringValue("koniec"), Warsaw));
                    return "Otwarto głosowanie. Opublikuj /klub-komendy karta.";
                });
            case "zamknij":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Zamknięto głosowanie", "klub", d => { ClubLifecycle.CheckRound(d, sub.StringValue("round")); return CommunityRules.CloseVoting(d, DateTimeOffset.UtcNow); }) ? "Zamknięto. Wyniki: /klub-komendy wyniki." : "Głosowanie już zamknięte.";
            case "ankieta-termin":
                ClubAdmin(user);
                await store.ChangeAuditedAsync(user.Id, "Otwarcie ankiety terminów", "klub", d =>
                {
                    if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)user).RoleIds, FeatureAccessService.IsAdmin(user), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                        throw new ArgumentException("Brak uprawnień.");
                    ClubMeetingPollRules.Create(d, sub.RequiredText("terminy", 500), Warsaw, DateTimeOffset.UtcNow);
                    return true;
                });
                return "Otwarto ankietę. Uczestnicy mogą wybrać terminy w /klub.";
            case "archiwum-odzyskaj":
                GuildInteractionGuards.RequireAdmin(user);
                if (!ulong.TryParse(sub.StringValue("wiadomosc"), out var archiveMessageId) || archiveMessageId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await ArchivePublisher.RecoverAsync(user, archiveMessageId, false);
            case "archiwum-zwolnij":
                GuildInteractionGuards.RequireAdmin(user);
                if (sub.StringValue("potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź kanał i wpisz USUŃ.");
                return await ArchivePublisher.RecoverAsync(user, 0, true);
            case "archiwum-dodaj":
                ClubAdmin(user);
                var archived = await store.ChangeAuditedAsync(user.Id, "Dodano starszą lekturę", "klub", d =>
                {
                    if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)user).RoleIds, FeatureAccessService.IsAdmin(user), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                        throw new ArgumentException("Brak uprawnień.");
                    return ClubArchiveRules.Import(d, sub.RequiredText("tytul", 180), sub.RequiredText("autor", 120), sub.RequiredText("miesiac", 7), sub.StringValue("okladka"));
                });
                return $"Dodano do archiwum: {archived.Title}.";
            case "ogloszenie-spotkania":
                ClubAdmin(user);
                return await _clubNotices.PublishAsync(user.Guild, user, ClubNoticeKind.Announcement);
            case "odzyskaj-ogloszenie":
                GuildInteractionGuards.RequireAdmin(user);
                if (!ulong.TryParse(sub.StringValue("wiadomosc"), out var noticeId) || noticeId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await _clubNotices.RecoverAsync(user, noticeId, false);
            case "zwolnij-ogloszenie":
                GuildInteractionGuards.RequireAdmin(user);
                if (sub.StringValue("potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź kanał i wpisz USUŃ.");
                return await _clubNotices.RecoverAsync(user, 0, true);
            case "karta-miesiaca":
                ClubAdmin(user);
                return await _clubCards.PublishAsync(user.Guild, user);
            case "odzyskaj-karte":
                GuildInteractionGuards.RequireAdmin(user);
                if (!ulong.TryParse(sub.StringValue("wiadomosc"), out var messageId) || messageId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await _clubCards.RecoverAsync(user, messageId, false);
            case "zwolnij-karte":
                GuildInteractionGuards.RequireAdmin(user);
                if (sub.StringValue("potwierdz") != "USUŃ")
                    throw new ArgumentException("Najpierw sprawdź kanał i wpisz USUŃ.");
                return await _clubCards.RecoverAsync(user, 0, true);
            case "karta":
                GuildInteractionGuards.RequireAdmin(user);
                var target = GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId);
                var snapshot = store.Read(d => d);
                if (!snapshot.VotingOpen || (snapshot.VotingDeadline is { } end && end <= DateTimeOffset.UtcNow))
                    throw new ArgumentException("Najpierw otwórz głosowanie.");
                var component = new ComponentBuilder();
                int row = 0;
                foreach (var group in snapshot.Proposals.Chunk(25))
                {
                    var menu = new SelectMenuBuilder().WithCustomId("clubvote:" + snapshot.RoundId + ":" + row).WithPlaceholder("Wybierz książkę");
                    foreach (var p in group)
                        menu.AddOption(BookIdentity.Clip(p.Title, 100), p.Id.ToString(CultureInfo.InvariantCulture), BookIdentity.Clip(p.Author, 100));
                    component.WithSelectMenu(menu, row: row++);
                }
                var header = $"📖 **{snapshot.RoundName}**\nWybierz książkę. Możesz zmienić głos aż do zamknięcia." + (snapshot.VotingDeadline is { } limit ? $"\nKoniec: <t:{limit.ToUnixTimeSeconds()}:F>" : "");
                await target.SendMessageAsync(header, components: component.Build(), allowedMentions: AllowedMentions.None);
                await store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, user.Id, "Publikacja głosowania", target.Id.ToString()); return true; });
                return "Opublikowano kartę.";
            case "wyniki":
                GuildInteractionGuards.RequireAdmin(user);
                var resultChannel = GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId);
                var lines = store.Read(d => { if (d.VotingOpen && d.HideLiveResults) throw new ArgumentException("Wyniki są ukryte do zakończenia głosowania."); return new[] { $"📊 **{d.RoundName} — {(d.VotingOpen ? "wyniki w trakcie" : "wyniki końcowe")}**" }.Concat(d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v => v == p.Id)).Select(p => $"#{p.Id} {p.Title} — {p.Author}: {d.Votes.Values.Count(v => v == p.Id)} gł.")).ToArray(); });
                foreach (var chunk in lines.Chunk(5))
                    await resultChannel.SendMessageAsync(string.Join("\n", chunk), allowedMentions: AllowedMentions.None);
                await store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, user.Id, "Publikacja wyników", resultChannel.Id.ToString()); return true; });
                return "Opublikowano wyniki.";
            case "historia":
                return store.Read(d => string.Join("\n", d.ClubHistory.TakeLast(10).Reverse().Select(r => $"{r.Closed:yyyy-MM-dd} — {r.Name}: " + string.Join(", ", r.Proposals.Where(p => r.Counts.Values.DefaultIfEmpty(0).Max() > 0 && r.Counts.GetValueOrDefault(p.Id) == r.Counts.Values.DefaultIfEmpty(0).Max()).Select(p => p.Title).DefaultIfEmpty("brak głosów")))));
            case "wycofaj":
                return await store.ChangeAsync(d => { return ClubLifecycle.RemoveProposal(d, sub.IntValue("id"), user.Id, false); }) ? "Wycofano." : "Nie znaleziono.";
            case "moderuj":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Moderacja propozycji", "klub", d => ClubLifecycle.RemoveProposal(d, sub.IntValue("id"), user.Id, true)) ? "Usunięto propozycję." : "Nie znaleziono propozycji.";
            case "reset":
                ClubAdmin(user);
                await store.ChangeAuditedAsync(user.Id, "Nowa runda", "klub", d => { ClubLifecycle.CheckRound(d, sub.StringValue("round")); ClubLifecycle.NewRound(d); return true; });
                return "Rozpoczęto zbieranie nowych propozycji. Aktualna lektura i historia pozostają.";
            case "dyskusja":
                GuildInteractionGuards.RequireAdmin(user);
                var discussion = GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId, false);
                await store.ChangeAuditedAsync(user.Id, "Kanał dyskusji", discussion.Id.ToString(), d => { d.ClubDiscussionChannel = discussion.Id; return true; });
                return "Ustawiono kanał dyskusji.";
            case "wydarzenie":
                GuildInteractionGuards.RequireAdmin(user);
                return await _clubEvents.PublishAsync(user, false, sub.RequiredText("nazwa", 100), sub.StringValue("start"), sub.IntInRange("minuty", 15, 1440), sub.RequiredText("miejsce", 100), Warsaw);
            case "wydarzenie-glosowe":
                ClubAdmin(user);
                return await _clubEvents.PublishAsync(user, true, sub.StringValue("nazwa"), sub.StringValue("start"), sub.IntInRange("minuty", 15, 1440), "", Warsaw);
            case "odzyskaj-wydarzenie":
                GuildInteractionGuards.RequireAdmin(user);
                if (!ulong.TryParse(sub.StringValue("wydarzenie"), out var eventId) || eventId == 0)
                    throw new ArgumentException("Podaj ID wydarzenia.");
                return await _clubEvents.RecoverAsync(user, eventId, false);
            case "zwolnij-wydarzenie":
                GuildInteractionGuards.RequireAdmin(user);
                if (sub.StringValue("potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź, czy wydarzenie nie zostało utworzone, i wpisz USUŃ.");
                return await _clubEvents.RecoverAsync(user, 0, true);
            case "odlacz-wydarzenie":
                GuildInteractionGuards.RequireAdmin(user);
                if (sub.StringValue("potwierdz") != "ODŁĄCZ")
                    throw new ArgumentException("Wpisz ODŁĄCZ. Operacja nie usuwa wydarzenia z Discorda.");
                return await _clubEvents.DetachAsync(user);
            default:
                throw new ArgumentException("Nieznana operacja klubu.");
        }
    }
    public async Task HandleVoteMenuAsync(SocketMessageComponent component)
    {
        try
        {
            if (component.GuildId != settings.GuildId || component.User is not SocketGuildUser ||
                component.Data.Values.Count() != 1 || !int.TryParse(component.Data.Values.Single(), out int id))
            {
                await component.RespondAsync("Nieprawidłowy głos.", ephemeral: true);
                return;
            }
            var round = component.Data.CustomId.Split(':');
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync(ephemeral: true));
            bool ok = await store.ChangeAsync(d => round.Length == 3 && round[1] == d.RoundId && CommunityRules.Vote(d, component.User.Id, id));
            await component.FollowupAsync(ok ? "Zapisano Twój głos." : "To głosowanie już nie jest aktywne.", ephemeral: true);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Club vote interaction failed"); try { if (component.HasResponded) await component.FollowupAsync("Nie udało się zapisać głosu.", ephemeral: true); else await component.RespondAsync("Nie udało się zapisać głosu.", ephemeral: true); } catch (Exception responseError) { logger.LogWarning(responseError, "Vote reply failed"); } }
    }

    public async Task HandleDmAsync(SocketMessageComponent component, string roundId, string action)
    {
        var owner = component.User.Id;
        if (action == "unsubscribe")
        {
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            await store.ChangeAsync(d => { d.ClubPending.Remove(owner); return d.ClubSubscribers.Remove(owner); });
            await component.ModifyOriginalResponseAsync(m => { m.Content = "Wyłączono powiadomienia klubu."; m.Components = new ComponentBuilder().Build(); });
            return;
        }
        var guild = client.GetGuild(settings.GuildId);
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var member = guild is null ? null : await client.Rest.GetGuildUserAsync(settings.GuildId, owner);
        if (member is null)
            throw new ArgumentException("Nie jesteś już członkiem serwera.");
        FeatureAccessService.Require(store.ReadAccess(), Feature.BookClub, (IGuildUser)member);
        var ok = int.TryParse(component.Data.Values.SingleOrDefault(), out var proposal) && await store.ChangeAsync(d => d.Integrations.Club.ClubDm && d.ClubSubscribers.Contains(owner) && d.RoundId == roundId && CommunityRules.Vote(d, owner, proposal));
        await component.FollowupAsync(ok ? "✓ Zapisano Twój głos." : "Głosowanie nie jest już dostępne.", ephemeral: true);
    }

    public async Task CloseExpiredVotingAsync(DateTimeOffset now)
    {
        if (store.VotingExpired(now))
            await store.ChangeAsync(d => d.VotingOpen && d.VotingDeadline is { } end && end <= now && CommunityRules.CloseVoting(d, now));
    }

    public Task RunSchedulerAsync(CancellationToken ct) =>
        new ClubScheduler(client, settings, store, logger, operations, ledger, _clubCards, _clubNotices).RunAsync(ct);
}
