using System.Text.Json;
using Discord;
using Discord.WebSocket;
namespace OazaBot.Infrastructure;

public sealed class PrivacyFeature(BotSettings settings,CommunityStore store,LibraryRepository library,ILogger<PrivacyFeature> logger)
{
    public static SlashCommandBuilder Command()=>new SlashCommandBuilder().WithName("moje-dane").WithDescription("Pobierz prywatny eksport swoich danych OazaBota na tym serwerze");
    public static object SelectOwn(CommunityData d,ulong owner)=>new {
        Profile=d.Social.Profiles.GetValueOrDefault(owner),
        Reminders=d.Reminders.Where(x=>x.Owner==owner).ToArray(),
        Deliveries=d.ReminderDeliveries.Where(x=>x.Owner==owner).ToArray(),
        ReadingGoals=d.ReadingGoals.Where(x=>x.Key.StartsWith(owner.ToString(System.Globalization.CultureInfo.InvariantCulture)+":",StringComparison.Ordinal)).ToDictionary(),
        Club=new {Proposals=d.Proposals.Where(x=>x.Owner==owner).ToArray(),Vote=d.Votes.TryGetValue(owner,out var vote)?(int?)vote:null,Subscribed=d.ClubSubscribers.Contains(owner),PastProposals=d.ClubHistory.SelectMany(x=>x.Proposals).Where(x=>x.Owner==owner).ToArray(),CurrentProposal=d.CurrentClubBook?.Owner==owner?d.CurrentClubBook:null},
        BuddyGroups=d.Social.Buddies.Where(x=>x.Owner==owner).ToArray(),
        BuddyMemberships=d.Social.BuddyMembers.Where(x=>x.User==owner).ToArray(),
        BingoEntries=d.Social.BingoEntries.Where(x=>x.Owner==owner).ToArray(),
        Challenges=d.Social.Challenges.Where(x=>x.Owner==owner).ToArray(),
        ChallengeMemberships=d.Social.ChallengeMembers.Where(x=>x.User==owner).ToArray(),
        Audit=d.AccessAudit.Where(x=>x.Actor==owner).ToArray()
    };
    public async Task ExportAsync(SocketSlashCommand c)
    {
        try{
            if(c.GuildId!=settings.GuildId||c.User is not SocketGuildUser u)throw new ArgumentException("Brak dostępu.");
            await InteractionTelemetry.ObserveAsync(c,c.DeferAsync(ephemeral:true));
            var own=store.Read(d=>SelectOwn(d,u.Id),includeSocial:true);
            var books=await library.ReadAsync(u.Id,d=>d.Books.ToArray());
            using var stream=new MemoryStream();
            await JsonSerializer.SerializeAsync(stream,new {Version=1,Guild=settings.GuildId,Owner=u.Id,ExportedAt=DateTimeOffset.UtcNow,Books=books,Data=own});
            stream.Position=0;
            await c.FollowupWithFileAsync(stream,"moje-dane-oazabot.json",text:"Prywatny eksport danych z tego serwera. Może zawierać Twoje notatki i treści przypomnień. Nie udostępniaj pliku bez sprawdzenia.",ephemeral:true,allowedMentions:AllowedMentions.None);
        }catch(Exception e){logger.LogWarning("Personal export failed: {Type}",e.GetType().Name);if(c.HasResponded)await c.FollowupAsync("Nie udało się wyeksportować danych.",ephemeral:true);else await c.RespondAsync("Nie udało się wyeksportować danych.",ephemeral:true);}
    }
}
