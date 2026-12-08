using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionArguments;

namespace OazaBot.Features.BuddyRead.Interactions;

internal sealed class BuddyReadPanel(CommunityStore store, LibraryRepository library)
{
    private static bool VisibleBuddy(SocketGuildUser u, BuddyGroup g)
    {
        var ch = u.Guild.GetTextChannel(g.Channel);
        return ch is not null && u.GetPermissions(ch).ViewChannel && u.GetPermissions(ch).SendMessages;
    }
    public async Task Buddies(SocketInteraction i, SocketGuildUser u, int page)
    {
        var list = store.ReadSocial(d => d.Social.Buddies.Where(x => !x.Closed && VisibleBuddy(u, x)).OrderByDescending(x => x.Id).ToArray());
        var b = Back(u, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "activities" : "home");
        if (Can(u, store.ReadAccess(), Feature.Library))
            b.WithButton("Utwórz wspólną lekturę", Id(u, "buddycreate"), ButtonStyle.Success, row: 1);
        page = Page(b, u, "buddypage", page, list.Length);
        Select(b, u, "buddyselect", "Wybierz lekturę", list.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        await Show(i, "🤝 Buddy Read", list.Length == 0 ? "Brak aktywnych wspólnych lektur. Utwórz pierwszą z własnej biblioteczki." : $"{list.Length} aktywnych lektur. Dołączając, udostępniasz swój postęp pozostałym uczestnikom.", b);
    }
    public async Task BuddyDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var data = store.ReadSocial(d => d.Social);
        var g = SocialRules.Buddy(data, id);
        Channel(u, g.Channel);
        var members = data.BuddyMembers.Where(x => x.Group == id).ToArray();
        var joined = members.Any(x => x.User == u.Id);
        var b = Back(u, "buddy");
        if (!g.Closed)
        {
            b.WithButton(joined ? "Opuść" : "Dołącz i udostępnij postęp", Id(u, (joined ? "buddyleave." : "buddyjoin.") + id), joined ? ButtonStyle.Secondary : ButtonStyle.Success, row: 0);
            if (joined)
                b.WithButton("Zapisz postęp", Id(u, "buddyprogress." + id), row: 0);
            if (g.Owner == u.Id || Admin(u))
            {
                if (g.Thread == 0)
                    b.WithButton("Utwórz publiczny wątek", Id(u, "buddythread." + id), row: 1);
                b.WithButton("Zakończ lekturę", Id(u, "confirm.buddy." + id), ButtonStyle.Danger, row: 1);
            }
        }
        var body = $"{Safe(g.Author)}\nUczestnicy: {members.Length} • {(g.Closed ? "zakończona" : "aktywna")}\n" + (g.Thread > 0 ? $"Dyskusja (publiczna dla kanału): <#{g.Thread}>\n" : "");
        if (joined)
            body += "\n**Postęp uczestników (widoczny dla członków grupy)**\n" + string.Join("\n", members.Take(30).Select(m => $"• {Safe(u.Guild.GetUser(m.User)?.DisplayName ?? "Czytelnik")}: {m.Progress}%"));
        await Show(i, "🤝 " + Safe(g.Title), body, b);
    }

    private readonly SemaphoreSlim _threads = new(1, 1);
    public async Task CreateThread(SocketInteraction i, SocketGuildUser u, int id)
    {
        if (!await _threads.WaitAsync(TimeSpan.FromSeconds(2)))
            throw new ArgumentException("Spróbuj ponownie za chwilę.");
        try
        {
            var g = store.ReadSocial(d => SocialRules.Buddy(d.Social, id));
            if (g.Owner != u.Id && !Admin(u) || g.Closed)
                throw new ArgumentException("Brak uprawnień.");
            if (g.Thread == 0)
            {
                var ch = Channel(u, g.Channel, true);
                var thread = await ch.CreateThreadAsync(Clip("Buddy Read – " + g.Title, 100), ThreadType.PublicThread, (ThreadArchiveDuration)1440);
                await store.ChangeSocialAsync(d => { int k = d.Social.Buddies.FindIndex(x => x.Id == id && !x.Closed); if (k < 0) throw new ArgumentException("Lektura zakończona."); d.Social.Buddies[k] = d.Social.Buddies[k] with { Thread = thread.Id }; return true; });
            }
        }
        finally { _threads.Release(); }
        await BuddyDetail(i, u, id);
    }

    public async Task OpenCreateFormAsync(SocketMessageComponent c, SocketGuildUser u, string bookId)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        await c.RespondWithModalAsync(Modal(u, "buddycreate." + Num(bookId), "Publiczna wspólna lektura").AddSelectMenu("Kanał dyskusji", "channel", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]).Build());
    }

    public async Task CreateAsync(SocketInteraction i, SocketGuildUser u, string bookId, string channel)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        var book = await library.GetAsync(u.Id, Num(bookId)) ?? throw new ArgumentException("Książka nie istnieje.");
        var ch = Channel(u, UserId(channel), true);
        var id = await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)u); FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); Channel(u, ch.Id, true); return SocialRules.CreateBuddy(d, u.Id, book, ch.Id); });
        await BuddyDetail(i, u, id);
    }

    public async Task SetMembershipAsync(SocketInteraction i, SocketGuildUser u, int id, bool join)
    {
        var g = store.ReadSocial(d => SocialRules.Buddy(d.Social, id));
        Channel(u, g.Channel);
        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); if (join) SocialRules.JoinBuddy(d.Social, id, u.Id); else d.Social.BuddyMembers.RemoveAll(x => x.Group == id && x.User == u.Id); return true; });
        await BuddyDetail(i, u, id);
    }

    public async Task OpenProgressAsync(SocketInteraction i, SocketGuildUser u, int id)
    {
        Channel(u, store.ReadSocial(d => SocialRules.Buddy(d.Social, id)).Channel);
        var b = Back(u, "buddy");
        Select(b, u, "progressvalue." + id, "Postęp", Enumerable.Range(0, 21).Select(n => ($"{n * 5}%", (n * 5).ToString(), (string?)null)));
        await Show(i, "Postęp lektury", "Wybierz procent ukończenia. Pozostali uczestnicy zobaczą tę wartość.", b);
    }

    public async Task SetProgressAsync(SocketInteraction i, SocketGuildUser u, int id, string value)
    {
        Channel(u, store.ReadSocial(d => SocialRules.Buddy(d.Social, id)).Channel);
        await store.ChangeSocialAsync(d => { FeatureAccessService.Require(d.Access, Feature.BuddyRead, (IGuildUser)u); SocialRules.SetProgress(d.Social, id, u.Id, Num(value)); return true; });
        await BuddyDetail(i, u, id);
    }
    public async Task CloseAsync(SocketGuildUser u, int id)
    {
        await store.ChangeSocialAsync(d =>
        {
            var g = SocialRules.Buddy(d.Social, id);
            if (g.Owner != u.Id && !Admin(u))
                throw new ArgumentException("Brak uprawnień.");
            int k = d.Social.Buddies.FindIndex(x => x.Id == id);
            d.Social.Buddies[k] = g with
            {
                Closed = true
            };
            if (Admin(u))
                CommunityStore.RecordAdmin(d, u.Id, "Zamknięcie buddy", id.ToString());
            return true;
        });
    }
}
