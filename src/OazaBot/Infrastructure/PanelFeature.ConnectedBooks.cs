using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    public const string LinkMessageCommand="Powiąż post z książką";
    public const string ViewBookMessageCommand="Zobacz książkę w poście";
    public static MessageCommandBuilder ViewConnectedBookCommand()=>new MessageCommandBuilder().WithName(ViewBookMessageCommand);
    public async Task OpenReadablePostAsync(SocketMessageCommand command)
    {
        try{
            if(!Authorized(command,out var user)||command.Data.Name!=ViewBookMessageCommand||
                command.Data.Message.Channel is not SocketThreadChannel thread||thread.Guild.Id!=user.Guild.Id)
                throw new ArgumentException("Użyj tej aplikacji w powiązanym poście na forum książkowym.");
            var link=ConnectedContentService.ReadablePost(store,user,thread.Id);
            var (embed,components)=ReadablePostPanel(user,link);
            await command.RespondAsync(embed:embed,components:components,ephemeral:true,allowedMentions:AllowedMentions.None);
        }catch(Exception ex){await Error(command,ex);}
    }
    private static (Embed,MessageComponent) ReadablePostPanel(SocketGuildUser user,BookPostLink link)
    {
        var b=Back(user,"books").WithButton("Chcę przeczytać",Uid(user,"posttbr."+link.ThreadId+"."+ConnectedContentService.Fingerprint(link)),ButtonStyle.Success,row:0);
        return (EmbedFor("📚 Książka w tym poście",$"**{link.Book.Title}** — {link.Book.Author}"+
            (link.Book.Isbn is {} isbn?$"\nISBN: {isbn}":"")+"\n\nDodaj do swojej listy lektur. Nie zmienisz posta ani istniejącego statusu książki."),PanelRows.Build(b));
    }
    public static MessageCommandBuilder ConnectedBookCommand()=>new MessageCommandBuilder().WithName(LinkMessageCommand);
    public async Task OpenConnectedPostAsync(SocketMessageCommand command)
    {
        try{
            if(!Authorized(command,out var user)||command.Data.Name!=LinkMessageCommand||
                command.Data.Message.Channel is not SocketThreadChannel thread||thread.Guild.Id!=user.Guild.Id)
                throw new ArgumentException("Użyj tej aplikacji we własnym poście na skonfigurowanym forum książkowym.");
            var link=ConnectedContentService.OwnPost(store,user,thread.Id);
            var (embed,components)=ConnectedPostPanel(user,thread.Id,link);
            await command.RespondAsync(embed:embed,components:components,ephemeral:true,allowedMentions:AllowedMentions.None);
        }catch(Exception ex){await Error(command,ex);}
    }
    private static (Embed,MessageComponent) ConnectedPostPanel(SocketGuildUser user,ulong threadId,BookPostLink? link,string? result=null)
    {
        var b=Back(user,"books");
        if(link is null)b.WithButton("Powiąż książkę",Uid(user,"connectpost."+threadId),ButtonStyle.Success,row:0);
        else b.WithButton("Odłącz książkę",Uid(user,"disconnectpost."+threadId),ButtonStyle.Danger,row:0);
        return (EmbedFor("📚 Książka w tym poście",(link is null?"Ten post nie ma jeszcze powiązanej książki.":$"Powiązana książka: **{link.Book.Title}** — {link.Book.Author}")+
            "\n\nZmiana dotyczy tylko powiązania, nie treści postu ani Twojej biblioteczki."+(result is null?"":"\n\n"+result)),PanelRows.Build(b));
    }
    private async Task<bool> HandleConnectedPostAsync(SocketMessageComponent component,SocketGuildUser user,string[] a)
    {
        if(a[0]=="posttbr"){
            if(a.Length!=3||!ulong.TryParse(a[1],out var threadId)||threadId==0||a[2].Length!=24)throw new ArgumentException("Otwórz aktualny panel.");
            await InteractionTelemetry.ObserveAsync(component,component.DeferAsync());
            var readable=ConnectedContentService.ReadablePost(store,user,threadId,a[2]);
            var added=await library.ChangeAsync(user.Id,d=>ConnectedContentService.AddToTbr(d,user.Id,readable.Book));
            var (be,bc)=await RenderBookDetail(user,added.Id,added.Added?"Dodano do listy Chcę przeczytać.":"Książka już była w Twojej biblioteczce; jej status i postęp pozostają bez zmian.");
            await Finish(component,be,bc);return true;
        }
        if(a[0] is not ("connectpost" or "disconnectpost"))return false;
        if(a.Length!=2||!ulong.TryParse(a[1],out var id)||id==0)throw new ArgumentException("Otwórz aktualny panel.");
        var link=ConnectedContentService.OwnPost(store,user,id);
        if(a[0]=="connectpost"){
            if(link is not null)throw new ArgumentException("Post ma już powiązanie. Najpierw je odłącz.");
            await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Powiąż post z książką").WithCustomId(Mid(user,"connectpost."+id))
                .AddTextInput("Tytuł","title",maxLength:180)
                .AddTextInput("Autor","author",maxLength:120)
                .AddTextInput("ISBN (opcjonalnie)","isbn",required:false,maxLength:30).Build());return true;
        }
        await InteractionTelemetry.ObserveAsync(component,component.DeferAsync());
        var removed=await ConnectedContentService.UnlinkOwnAsync(store,user,$"https://discord.com/channels/{user.Guild.Id}/{id}");
        var (embed,components)=ConnectedPostPanel(user,id,ConnectedContentService.OwnPost(store,user,id),removed?"Odłączono książkę.":"Nie było powiązania.");
        await Finish(component,embed,components);return true;
    }
    private async Task ConnectPostModalAsync(SocketModal modal,SocketGuildUser user,string[] a,Func<string,string> get)
    {
        if(a.Length!=2||!ulong.TryParse(a[1],out var id)||id==0)throw new ArgumentException("Otwórz aktualny panel.");
        var book=ConnectedBook.Create(get("title"),get("author"),get("isbn"));
        await ConnectedContentService.LinkOwnAsync(store,user,$"https://discord.com/channels/{user.Guild.Id}/{id}",book);
        var (embed,components)=ConnectedPostPanel(user,id,ConnectedContentService.OwnPost(store,user,id),"Zapisano powiązanie.");
        await Finish(modal,embed,components);
    }
}
