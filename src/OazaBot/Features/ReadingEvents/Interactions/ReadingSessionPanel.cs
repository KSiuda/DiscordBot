using System.Globalization;
using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Features.ReadingEvents.Interactions;

internal sealed class ReadingSessionPanel(CommunityStore store)
{
    private static bool SessionAccess(SocketGuildUser u, ServerIntegrations s, ReadingSession r)
        => ReadingEventRules.SessionMapped(s, r) && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionAnnouncements, r.AnnouncementChannel) && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionChat, r.ChatChannel);
    internal static bool SessionChannels(SocketGuildUser u, ServerIntegrations s)
        => s.Club.ReadingSessions && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionAnnouncements, s.Get(IntegrationSlot.ReadingSessionAnnouncements)) && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionChat, s.Get(IntegrationSlot.ReadingSessionChat));
    public async Task ReadingEventHome(SocketInteraction i, SocketGuildUser u)
    {
        var d = store.Read(x => x);
        var b = Back(u);
        if (SessionChannels(u, d.Integrations))
            b.WithButton("Czytanki", Id(u, "sessions.0"), row: 0);
        if (FeatureDependencies.Journal(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            b.WithButton("Dziennik czytelniczy", Id(u, "journal"), row: 0);
        if (FeatureDependencies.Chronicle(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            b.WithButton("Kronika Oazy", Id(u, "chronicle.month"), row: 1);
        await Show(i, "📚 Wydarzenia czytelnicze", "Harmonogram wspólnych lektur, dobrowolne wpisy do dziennika i podsumowania Oazy. Dostęp zależy od konfiguracji i uprawnień.", b);
    }
    public async Task ReadingSessions(SocketInteraction i, SocketGuildUser u, int page)
    {
        var s = store.ReadIntegrations();
        var b = Back(u, "events");
        if (!SessionChannels(u, s))
        {
            await Show(i, "📖 Czytanki", "Brak dostępu do skonfigurowanych kanałów lub funkcja wyłączona.", b);
            return;
        }
        var rows = s.ReadingSessions.Where(x => SessionAccess(u, s, x) && (Admin(u) || !x.Cancelled && x.Start > DateTimeOffset.UtcNow)).OrderBy(x => x.Start).ToArray();
        page = Page(b, u, "sessions", page, rows.Length, 15);
        Select(b, u, "sessionopen", "Wybierz termin", rows.Skip(page * 15).Take(15).Select(x => (x.Title, x.Id, (string?)(x.Cancelled ? "Odwołana" : x.Start.ToString("dd.MM.yyyy HH:mm zzz")))));
        if (Admin(u))
            b.WithButton("Dodaj termin", Id(u, "sessioncreate"), ButtonStyle.Success, row: 1);
        await Show(i, "📖 Czytanki", $"Terminy w istniejących kanałach. Dostępne wpisy: {rows.Length}.\n[Ogłoszenia](https://discord.com/channels/{u.Guild.Id}/{s.Get(IntegrationSlot.ReadingSessionAnnouncements)}) • [Rozmowy](https://discord.com/channels/{u.Guild.Id}/{s.Get(IntegrationSlot.ReadingSessionChat)})\nPrzypomnienia są osobiste i dobrowolne.", b);
    }
    public async Task OpenSessionForm(SocketMessageComponent i, SocketGuildUser u)
    {
        RequireAdmin(u);
        if (!SessionChannels(u, store.ReadIntegrations()))
            throw new ArgumentException("Najpierw skonfiguruj kanały Czytanek.");
        await i.RespondWithModalAsync(Modal(u, "sessioncreate", "Nowa Czytanka")
            .AddTextInput("Lektura lub temat", "title", maxLength: 180)
            .AddTextInput("Termin: RRRR-MM-DD GG:MM +HH:MM", "start", placeholder: "2027-01-15 19:00 +01:00", maxLength: 23).Build());
    }
    public async Task SaveSession(SocketInteraction i, SocketGuildUser u, string title, string raw)
    {
        RequireAdmin(u);
        if (!DateTimeOffset.TryParseExact(raw, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            throw new ArgumentException("Podaj termin wraz z przesunięciem UTC, np. +01:00.");
        var id = await store.ChangeAuditedAsync(u.Id, "Dodano Czytankę", "harmonogram", d =>
        {
            if (!SessionChannels(u, d.Integrations))
                throw new ArgumentException("Kanały są niedostępne.");
            return ReadingEventRules.CreateSession(d.Integrations, title, start, DateTimeOffset.UtcNow).Id;
        });
        await SessionDetail(i, u, id);
    }
    public async Task SessionDetail(SocketInteraction i, SocketGuildUser u, string id)
    {
        var s = store.ReadIntegrations();
        var r = ReadingEventRules.Session(s, id);
        if (!SessionAccess(u, s, r))
            throw new ArgumentException("Termin niedostępny.");
        var b = Back(u, "sessions.0");
        var reminder = store.Read(d => d.Reminders.Any(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id));
        if (reminder || !r.Cancelled && r.Start.AddHours(-1) > DateTimeOffset.UtcNow && Can(u, store.ReadAccess(), Feature.Reminders))
            b.WithButton(reminder ? "Anuluj moje przypomnienie" : "Przypomnij mi godzinę wcześniej", Id(u, (reminder ? "sessionunrem." : "sessionrem.") + id), row: 0);
        if (Admin(u))
        {
            if (!r.Cancelled && r.Start > DateTimeOffset.UtcNow)
                b.WithButton("Odwołaj", Id(u, "sessionconfirm.cancel." + id), ButtonStyle.Danger, row: 1);
            b.WithButton("Usuń z harmonogramu", Id(u, "sessionconfirm.delete." + id), ButtonStyle.Danger, row: 1);
        }
        await Show(i, "📖 " + Safe(r.Title), (r.Cancelled ? "**Odwołana**\n" : "") + $"Termin: <t:{r.Start.ToUnixTimeSeconds()}:F>\n[Rozmowy Czytanek](https://discord.com/channels/{u.Guild.Id}/{r.ChatChannel})\n" + (reminder ? "Przypomnienie ustawione." : "Nie masz przypomnienia."), b);
    }
    public async Task SessionReminder(SocketInteraction i, SocketGuildUser u, string id, bool remove)
    {
        await store.ChangeAsync(d =>
        {
            var r = ReadingEventRules.Session(d.Integrations, id);
            if (!SessionAccess(u, d.Integrations, r))
                throw new ArgumentException("Termin niedostępny.");
            var text = ReadingEventRules.ReminderText(r);
            if (remove)
            {
                d.Reminders.RemoveAll(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
                d.ReminderDeliveries.RemoveAll(x => x.Owner == u.Id && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
                return true;
            }
            FeatureAccessService.Require(d.Access, Feature.Reminders, (IGuildUser)u);
            var due = ReadingEventRules.ReminderDue(r, DateTimeOffset.UtcNow);
            if (!d.Reminders.Any(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id))
                CommunityRules.AddReminder(d, u.Id, 0, due, text, readingSessionId: id);
            return true;
        });
        await SessionDetail(i, u, id);
    }
    public async Task ChangeSession(SocketInteraction i, SocketGuildUser u, string id, bool remove)
    {
        RequireAdmin(u);
        await store.ChangeAuditedAsync(u.Id, remove ? "Usunięto Czytankę" : "Odwołano Czytankę", id, d =>
        {
            var r = ReadingEventRules.Session(d.Integrations, id);
            if (!SessionAccess(u, d.Integrations, r))
                throw new ArgumentException("Termin niedostępny.");
            ReadingEventRules.CancelSession(d, id, remove);
            return true;
        });
        await ReadingSessions(i, u, 0);
    }
    public async Task ConfirmChangeAsync(SocketMessageComponent c, SocketGuildUser u, string action, string id)
    {
        RequireAdmin(u);
        var s = store.ReadIntegrations();
        var r = ReadingEventRules.Session(s, id);
        if (!SessionAccess(u, s, r) || action is not ("cancel" or "delete"))
            throw new ArgumentException("Termin niedostępny.");
        await Show(c, "Potwierdź zmianę", "Odwołanie lub usunięcie terminu usuwa oczekujące przypomnienia utworzone dla tej Czytanki. Nie usuwa wiadomości z Discorda.", Back(u, "sessions.0").WithButton("Potwierdź", Id(u, "sessionchange." + action + "." + id), ButtonStyle.Danger, row: 0));
    }
}
