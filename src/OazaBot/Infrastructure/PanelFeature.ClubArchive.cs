using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    private async Task ArchiveCard(SocketMessageComponent component, SocketGuildUser user, int page)
    {
        var d = store.Read(x => x);
        if (!d.Integrations.Club.ReadingArchive)
            throw new ArgumentException("Archiwum lektur jest wyłączone.");
        var entries = ClubArchiveRules.Entries(d);
        var b = Back(user, "club");
        if (entries.Length == 0)
        {
            await Update(component, "📚 Archiwum lektur", "Nie ma jeszcze zapisanych lektur.", b);
            return;
        }
        page = Math.Clamp(page, 0, entries.Length - 1);
        b.WithButton("◀ Poprzednia", Uid(user, "archive." + Math.Max(0, page - 1)), disabled: page == 0, row: 0)
            .WithButton("Następna ▶", Uid(user, "archive." + Math.Min(entries.Length - 1, page + 1)), disabled: page == entries.Length - 1, row: 0);
        var entry = entries[page];
        var key = entry.Id + "." + entry.Revision;
        if (ClubAdmin(user))
        {
            b.WithButton("Edytuj", Uid(user, "archiveedit." + key), row: 1)
                .WithButton("Usuń wpis", Uid(user, "archiveremove." + key), ButtonStyle.Danger, row: 1);
            if (ArchiveCardRules.Enabled(d) && d.Integrations.Get(IntegrationSlot.ClubArchive) != 0)
                b.WithButton(ArchiveCardRules.Published(d.Integrations, entry.Id) is null ? "Opublikuj kartę" : "Odśwież kartę", Uid(user, "archivepublish." + key), ButtonStyle.Success, row: 2);
        }
        var embed = ClubArchiveRules.Render(entry, user.Guild.Id, page + 1, entries.Length);
        if (component.HasResponded)
            await Finish(component, embed, PanelRows.Build(b));
        else
            await component.UpdateAsync(m => { m.Content = ""; m.Embed = embed; m.Components = PanelRows.Build(b); m.AllowedMentions = AllowedMentions.None; });
    }

    private static bool ArchiveManager(CommunityData d, SocketGuildUser u)
        => FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)u).RoleIds, FeatureAccessService.IsAdmin(u), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole));
    private async Task<bool> HandleArchiveAsync(SocketMessageComponent c, SocketGuildUser u, string[] a)
    {
        if (a[0] == "archive")
        {
            if (a.Length != 2 || !int.TryParse(a[1], out var page))
                throw new ArgumentException("Otwórz aktualny panel.");
            await ArchiveCard(c, u, page);
            return true;
        }
        if (a[0] is not ("archiveedit" or "archiveremove" or "archiveremoveok" or "archivepublish"))
            return false;
        if (!ClubAdmin(u) || a.Length != 3 || !int.TryParse(a[2], out var revision))
            throw new ArgumentException("Brak dostępu lub nieaktualny panel.");
        var entry = store.Read(d => ClubArchiveRules.Get(d, a[1], revision));
        var key = entry.Id + "." + entry.Revision;
        switch (a[0])
        {
            case "archiveedit":
                await c.RespondWithModalAsync(new ModalBuilder().WithTitle("Edytuj lekturę archiwalną").WithCustomId(Mid(u, "archiveedit." + key))
                    .AddTextInput("Tytuł", "title", value: entry.Title, maxLength: 180)
                    .AddTextInput("Autor", "author", value: entry.Author, maxLength: 120)
                    .AddTextInput("Miesiąc (RRRR-MM)", "month", value: entry.Month.ToString("yyyy-MM"), maxLength: 7)
                    .AddTextInput("Adres HTTPS okładki", "cover", value: entry.CoverUrl, maxLength: 500, required: false).Build());
                return true;
            case "archiveremove":
                await Update(c, "Usuń wpis archiwalny", $"Usunąć **{entry.Title}** z archiwum bota? Nie usunie to opublikowanej wiadomości na Discordzie.",
                    Back(u, "clubadmin").WithButton("Tak, usuń wpis", Uid(u, "archiveremoveok." + key), ButtonStyle.Danger, row: 0));
                return true;
            case "archiveremoveok":
                await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                await store.ChangeAuditedAsync(u.Id, "Usunięcie wpisu archiwum", entry.Id, d =>
                {
                    if (!ArchiveManager(d, u))
                        throw new ArgumentException("Brak dostępu.");
                    ClubArchiveRules.Remove(d, entry.Id, revision);
                    return true;
                });
                await Result(c, u, "clubadmin", "Usunięto wpis z archiwum; wiadomości Discorda nie zostały usunięte.");
                return true;
            case "archivepublish":
                await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                var result = await community.ArchivePublisher.PublishAsync(u, entry.Id, revision);
                await Result(c, u, "clubadmin", result);
                return true;
            default:
                return false;
        }
    }
    private async Task EditArchiveModalAsync(SocketModal m, SocketGuildUser u, string[] a, Func<string, string> get)
    {
        if (!ClubAdmin(u) || a.Length != 3 || !int.TryParse(a[2], out var revision))
            throw new ArgumentException("Brak dostępu lub nieaktualny panel.");
        await store.ChangeAuditedAsync(u.Id, "Edycja wpisu archiwum", a[1], d =>
        {
            if (!ArchiveManager(d, u))
                throw new ArgumentException("Brak dostępu.");
            return ClubArchiveRules.Edit(d, a[1], revision, get("title"), get("author"), get("month"), get("cover"));
        });
        var (embed, components) = await Render(u, "clubadmin", "Zapisano zmiany. Opublikowaną kartę można odświeżyć w archiwum.");
        await Finish(m, embed, components);
    }
}
