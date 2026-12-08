using OazaBot.Features.Challenges;
using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Features.ReadingEvents.Interactions;

internal sealed class ReadingJournalPanel(CommunityStore store, LibraryRepository library)
{
    private static DateOnly Today => SocialRules.Today;
    private SocketTextChannel JournalChannel(SocketGuildUser u, CommunityData d)
    {
        var id = d.Integrations.Get(IntegrationSlot.BookJournal);
        if (!d.Integrations.Club.JournalSharing || !Can(u, d.Access, Feature.Library) || !FeatureDependencies.Visible(u, IntegrationSlot.BookJournal, id) || u.Guild.GetTextChannel(id) is not { } channel ||
            !u.GetPermissions(channel).SendMessages || !u.Guild.CurrentUser.GetPermissions(channel).SendMessages)
            throw new ArgumentException("Dziennik jest wyłączony, niedostępny lub brakuje uprawnień do wysyłania.");
        return channel;
    }
    public async Task JournalHome(SocketInteraction i, SocketGuildUser u)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var b = Back(u, "events").WithButton("Ukończona książka", Id(u, "journalbooks.0"), row: 0);
        if (Can(u, store.ReadAccess(), Feature.Challenges))
            b.WithButton("Osiągnięcie", Id(u, "journalgoals.0"), row: 0);
        var own = store.ReadSocial(d => d.Social.JournalPublications.Where(x => x.Owner == u.Id).ToArray());
        await Show(i, "📚 Dziennik czytelniczy", $"Zapisane publikacje: {own.Count(x => x.MessageId != 0)} • wymagające sprawdzenia: {own.Count(x => x.MessageId == 0)}.\\n".Replace("\\n", "\n") + "Wybierz własną ukończoną lekturę lub osiągnięcie. Przed wysłaniem zobaczysz treść i odbiorcę. Nie udostępniamy notatek, ocen ani półki.\n[Kanał dziennika](https://discord.com/channels/" + u.Guild.Id + "/" + channel.Id + ")", b);
    }
    public async Task JournalPick(SocketInteraction i, SocketGuildUser u, string kind, int page)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var b = Back(u, "journal");
        if (kind == "book")
        {
            var books = await library.ReadAsync(u.Id, d => d.Books.Where(x => x.Owner == u.Id && x.Status == "przeczytana" && x.Finished != DateTimeOffset.MinValue && SocialRules.Date(x) <= Today).OrderByDescending(x => x.Finished).ToArray());
            page = Page(b, u, "journalbooks", page, books.Length, 15);
            Select(b, u, "journalpick.book", "Wybierz ukończoną książkę", books.Skip(page * 15).Take(15).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        }
        else
        {
            FeatureAccessService.Require(store.ReadAccess(), Feature.Challenges, (IGuildUser)u);
            var goals = store.ReadSocial(d => d.Social.Challenges.Where(x => x.Owner == u.Id && !x.Group).OrderByDescending(x => x.Id).ToArray());
            page = Page(b, u, "journalgoals", page, goals.Length, 15);
            Select(b, u, "journalpick.goal", "Wybierz osiągnięte wyzwanie", goals.Skip(page * 15).Take(15).Select(x => (x.Name, x.Id.ToString(), (string?)ChallengeV2Rules.Unit(x))));
        }
        await Show(i, "📚 Wybierz wpis", "Dostępne są tylko własne dane. Osiągnięcie zostanie zweryfikowane przed publikacją.", b);
    }
    private async Task<string> JournalContent(SocketGuildUser u, string kind, int id)
    {
        if (kind == "book")
        {
            var book = await library.GetAsync(u.Id, id) ?? throw new ArgumentException("Książka niedostępna.");
            return ReadingEventRules.BookEntry(book, u.Id, Today);
        }
        if (kind != "goal")
            throw new ArgumentException("Nieznany wpis.");
        FeatureAccessService.Require(store.ReadAccess(), Feature.Challenges, (IGuildUser)u);
        var c = store.ReadSocial(d => SocialRules.Challenge(d.Social, id, u.Id));
        var progress = await library.ReadAsync(u.Id, d => ChallengeV2Rules.PersonalProgress(c, u.Id, d.Books, Today));
        return ReadingEventRules.ChallengeEntry(c, u.Id, progress);
    }
    public async Task JournalPreview(SocketInteraction i, SocketGuildUser u, string kind, int id)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var content = await JournalContent(u, kind, id);
        var b = Back(u, "journal").WithButton("Opublikuj wpis", Id(u, "jpub." + kind + "." + id + "." + channel.Id + "." + ReadingEventRules.Fingerprint(content)), ButtonStyle.Success, row: 0);
        await Show(i, "Potwierdź publikację", "**" + Safe(content) + "**\nWpis przypisany do Ciebie (wzmianka bez powiadomienia) zostanie wysłany na <#" + channel.Id + ">. Każdy z dostępem do tego kanału będzie mógł go zobaczyć. Usunięcie danych bota nie usuwa wiadomości Discorda.", b);
    }
    public async Task JournalPublish(SocketInteraction i, SocketGuildUser u, string kind, int id, ulong channelId, string fingerprint)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var content = await JournalContent(u, kind, id);
        if (channel.Id != channelId || ReadingEventRules.Fingerprint(content) != fingerprint)
            throw new ArgumentException("Treść lub kanał się zmieniły. Otwórz aktualny podgląd.");
        var key = ReadingEventRules.JournalKey(kind, id);
        var reservation = await store.ChangeSocialAsync(d =>
        {
            if (JournalChannel(u, d).Id != channelId)
                throw new ArgumentException("Kanał się zmienił.");
            return ReadingEventRules.ReserveJournal(d, u.Id, channelId, key, DateTimeOffset.UtcNow);
        });
        // Reserve before external send; on ambiguous failure do not retry automatically.
        if (JournalChannel(u, store.Read(x => x)).Id != channelId)
            throw new ArgumentException("Kanał zmienił się przed wysłaniem. Wpis zarezerwowany; sprawdź stan w dzienniku.");
        var message = await channel.SendMessageAsync("📚 " + Safe(content) + "\nCzytelnik: <@" + u.Id + ">", allowedMentions: AllowedMentions.None);
        var done = await store.ChangeSocialAsync(d => ReadingEventRules.CompleteJournal(d.Social, reservation, message.Id));
        await Show(i, "📚 Dziennik", done ? $"Opublikowano: [zobacz wpis](https://discord.com/channels/{u.Guild.Id}/{channelId}/{message.Id})." : "Wiadomość wysłana, lecz zapis wymaga sprawdzenia. Nie ponawiaj publikacji.", Back(u, "journal"));
    }
}
