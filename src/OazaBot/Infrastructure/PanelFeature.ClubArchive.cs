using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    private async Task ArchiveCard(SocketMessageComponent component,SocketGuildUser user,int page)
    {
        var d=store.Read(x=>x);
        if(!d.Integrations.Club.ReadingArchive)throw new ArgumentException("Archiwum lektur jest wyłączone.");
        var entries=ClubArchiveRules.Entries(d);
        var b=Back(user,"club");
        if(entries.Length==0){await Update(component,"📚 Archiwum lektur","Nie ma jeszcze zapisanych lektur.",b);return;}
        page=Math.Clamp(page,0,entries.Length-1);
        b.WithButton("◀ Poprzednia",Uid(user,"archive."+Math.Max(0,page-1)),disabled:page==0,row:0)
            .WithButton("Następna ▶",Uid(user,"archive."+Math.Min(entries.Length-1,page+1)),disabled:page==entries.Length-1,row:0);
        var embed=ClubArchiveRules.Render(entries[page],user.Guild.Id,page+1,entries.Length);
        if(component.HasResponded)await Finish(component,embed,PanelRows.Build(b));
        else await component.UpdateAsync(m=>{m.Content="";m.Embed=embed;m.Components=PanelRows.Build(b);m.AllowedMentions=AllowedMentions.None;});
    }
}
