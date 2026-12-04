using Discord;
using Discord.WebSocket;
namespace OazaBot.Infrastructure;

// Only ManageGuild may configure policy. IDs, never role names, are authoritative.
public sealed class AccessPanel(BotSettings settings,CommunityStore store,ILogger<AccessPanel> logger)
{
    public static SlashCommandBuilder Command()=>new SlashCommandBuilder().WithName("uprawnienia").WithDescription("Zarządzaj rolami i dostępem do funkcji").WithDefaultMemberPermissions(GuildPermission.ManageGuild);
    private SocketGuildUser Admin(SocketInteraction i)=>i.GuildId==settings.GuildId&&i.User is SocketGuildUser u&&u.GuildPermissions.ManageGuild?u:throw new ArgumentException("Brak uprawnień.");
    private static string Id(SocketGuildUser u,string key)=>$"access:{u.Id}:{key}";
    private static string[] Parse(SocketGuildUser u,string id){var p=id.Split(':');if(p.Length!=3||p[0]!="access"||p[1]!=u.Id.ToString())throw new ArgumentException("To nie Twój panel.");return p[2].Split('.');}
    private static ulong Role(SocketGuildUser u,string? raw){if(!ulong.TryParse(raw,out var id)||id==u.Guild.Id||u.Guild.GetRole(id) is null)throw new ArgumentException("Wybierz istniejącą rolę inną niż @everyone.");return id;}
    private static Feature ParseFeature(string raw)=>Enum.TryParse<Feature>(raw,out var f)&&Enum.IsDefined(f)&&f!=Feature.BookClub?f:throw new ArgumentException("Nieznana funkcja.");
    private static string RoleName(SocketGuildUser u,ulong id)=>id==0?"nieustawiona":u.Guild.GetRole(id)?.Name??$"usunięta rola ({id})";
    private async Task Show(SocketInteraction i,SocketGuildUser u,string? notice=null)
    {
        var p=store.ReadAccess();var lines=p.LevelRoles.OrderBy(x=>x.Value).Select(x=>$"• {BookIdentity.Clip(RoleName(u,x.Key),80)} → {x.Value}");
        var body="**Role poziomowe**\n"+(p.LevelRoles.Count==0?"Brak mapowania.":string.Join("\n",lines))+"\n\n**Klub (niezależny od poziomu):** "+(p.Threshold(Feature.BookClub)==-1?"wyłączony dla wszystkich":p.ClubRoleId==0?"tylko administracja":RoleName(u,p.ClubRoleId)+" + administracja")+"\n\n**Dostęp do funkcji**\n"+string.Join("\n",Enum.GetValues<Feature>().Where(f=>f!=Feature.BookClub).Select(f=>FeatureAccessService.Label(f)+": "+(p.Threshold(f) switch{-2=>"tylko administracja",-1=>"wyłączone dla wszystkich",0=>"wszyscy",var n=>$"od {n} + administracja"})))+(notice is null?"":"\n\n"+notice);
        var menu=new SelectMenuBuilder().WithCustomId(Id(u,"feature")).WithPlaceholder("Zmień próg funkcji");
        foreach(var f in Enum.GetValues<Feature>().Where(f=>f!=Feature.BookClub))menu.AddOption(FeatureAccessService.Label(f),f.ToString());
        var b=PanelRows.Create().WithSelectMenu(menu,row:0).WithButton("Dodaj / zmień rolę poziomową",Id(u,"level"),row:1).WithButton("Usuń mapowanie",Id(u,"remove"),ButtonStyle.Secondary,disabled:p.LevelRoles.Count==0,row:1).WithButton("Ustaw rolę klubu",Id(u,"club"),row:2).WithButton("Tylko administracja",Id(u,"clubadminonly"),ButtonStyle.Secondary,disabled:p.ClubRoleId==0&&p.Threshold(Feature.BookClub)!=-1,row:2).WithButton("Wyłącz klub",Id(u,"clubclear"),ButtonStyle.Danger,disabled:p.Threshold(Feature.BookClub)==-1,row:2).WithButton("Administracja",$"panel:{u.Id}:nav:admin",ButtonStyle.Secondary,row:3).WithButton("Historia zmian",Id(u,"audit"),row:3);
        var e=new EmbedBuilder().WithTitle("🔐 Role i uprawnienia").WithDescription(BookIdentity.Clip(body,4000)).WithColor(new Color(0xD6A34A)).Build();var components=PanelRows.Build(b);
        if(i.HasResponded)await i.ModifyOriginalResponseAsync(m=>{m.Content="";m.Embed=e;m.Components=components;m.AllowedMentions=AllowedMentions.None;});
        else if(i is SocketMessageComponent c)await c.UpdateAsync(m=>{m.Content="";m.Embed=e;m.Components=components;m.AllowedMentions=AllowedMentions.None;});
        else await i.RespondAsync(embed:e,components:components,ephemeral:true,allowedMentions:AllowedMentions.None);
    }
    public async Task OpenAsync(SocketSlashCommand c){try{var u=Admin(c);await Show(c,u);}catch(Exception e){await Error(c,e);}}
    public async Task HandleAsync(SocketMessageComponent c)
    {
        try{
            var u=Admin(c);var a=Parse(u,c.Data.CustomId);
            if(a[0]=="home"){await Show(c,u);return;}
            if(a[0]=="audit"){var entries=store.RecentAccessAudit();var body=entries.Length==0?"Brak zapisanych zmian.":string.Join("\n",entries.Select(e=>$"<t:{e.At.ToUnixTimeSeconds()}:f> • <@{e.Actor}> • {e.Target}: {e.Before} → {e.After}"));var b=PanelRows.Create().WithButton("Wstecz",Id(u,"home"));await c.UpdateAsync(m=>{m.Content="";m.Embed=new EmbedBuilder().WithTitle("Historia administracyjna").WithDescription(BookIdentity.Clip(body,4000)).Build();m.Components=PanelRows.Build(b);m.AllowedMentions=AllowedMentions.None;});return;}
            if(a[0] is "clubclear" or "clubadminonly"){await InteractionTelemetry.ObserveAsync(c,c.DeferAsync());await store.ChangeAccessAsync(u.Id,p=>{if(a[0]=="clubadminonly"){p.ClubRoleId=0;p.Minimum[Feature.BookClub]=-2;}else p.Minimum[Feature.BookClub]=-1;});await Show(c,u,a[0]=="clubclear"?"Klub wyłączony dla wszystkich.":"Klub tylko dla administracji.");return;}
            var m=new ModalBuilder().WithCustomId(Id(u,a[0])).WithTitle(a[0] switch{"level"=>"Rola poziomowa","remove"=>"Usuń mapowanie","club"=>"Rola klubu",_=>"Próg funkcji"});
            if(a[0]=="feature"){
                var feature=ParseFeature(c.Data.Values.Single());var levels=store.ReadAccess().LevelRoles.Values.Distinct().Order().ToArray();
                var options=new List<SelectMenuOptionBuilder>{new("Tylko administracja","-2"),new("Wszyscy","0"),new("Wyłączone dla wszystkich","-1")};
                options.AddRange(levels.Select(n=>new SelectMenuOptionBuilder("Od poziomu "+n,n.ToString())));
                m.WithCustomId(Id(u,"threshold."+feature)).AddSelectMenu("Minimalny poziom","minimum",options,placeholder:"Wybierz próg");
            }else if(a[0]=="remove"){
                var options=store.ReadAccess().LevelRoles.OrderBy(x=>x.Value).Select(x=>new SelectMenuOptionBuilder(BookIdentity.Clip(RoleName(u,x.Key)+" • "+x.Value,100),x.Key.ToString())).ToList();
                if(options.Count==0)throw new ArgumentException("Nie ma mapowań do usunięcia.");
                m.AddSelectMenu("Usuń mapowanie","role",options,placeholder:"Wybierz mapowanie");
            }else if(a[0] is "level" or "club"){
                m.AddSelectMenu("Rola Discord","role",type:ComponentType.RoleSelect);
                if(a[0]=="level")m.AddTextInput("Minimalny poziom","level",maxLength:4,placeholder:"np. 21");
            }else throw new ArgumentException("Nieznana operacja.");
            await c.RespondWithModalAsync(m.Build());
        }catch(Exception e){await Error(c,e);}
    }
    public async Task HandleModalAsync(SocketModal m)
    {
        try{
            var u=Admin(m);var a=Parse(u,m.Data.CustomId);string Get(string k)=>m.Data.Components.FirstOrDefault(c=>c.CustomId==k) is {} c?(c.Values?.SingleOrDefault()??c.Value??""):"";
            await InteractionTelemetry.ObserveAsync(m,m.DeferAsync(ephemeral:true));
            await store.ChangeAccessAsync(u.Id,p=>{
                switch(a[0]){
                    case "level":{var role=Role(u,Get("role"));if(!int.TryParse(Get("level"),out var level)||level<1||level>9999)throw new ArgumentException("Poziom musi być z zakresu 1–9999.");if(p.LevelRoles.Count>=20&&!p.LevelRoles.ContainsKey(role))throw new ArgumentException("Limit 20 ról poziomowych.");p.LevelRoles[role]=level;break;}
                    case "remove":if(!ulong.TryParse(Get("role"),out var removeRole)||!p.LevelRoles.Remove(removeRole))throw new ArgumentException("Nie znaleziono mapowania.");break;
                    case "club":p.ClubRoleId=Role(u,Get("role"));p.Minimum[Feature.BookClub]=-2;break;
                    case "threshold":{var feature=ParseFeature(a[1]);if(!int.TryParse(Get("minimum"),out var level)||(level!=-2&&level!=-1&&level!=0&&!p.LevelRoles.ContainsValue(level)))throw new ArgumentException("Wybierz skonfigurowany poziom.");p.Minimum[feature]=level;break;}
                    default:throw new ArgumentException("Nieznana operacja.");
                }
            });await Show(m,u,"Zapisano. Zmiany obowiązują od razu.");
        }catch(Exception e){await Error(m,e);}
    }
    private async Task Error(SocketInteraction i,Exception e)
    {
        logger.LogWarning(e,"Access configuration failed");var msg=e is ArgumentException?e.Message:"Nie udało się zmienić uprawnień.";
        if(i.HasResponded)await i.FollowupAsync(msg,ephemeral:true,allowedMentions:AllowedMentions.None);else await i.RespondAsync(msg,ephemeral:true,allowedMentions:AllowedMentions.None);
    }
}
