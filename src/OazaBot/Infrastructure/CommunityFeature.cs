using Discord;
using Discord.WebSocket;
using System.Globalization;
namespace OazaBot.Infrastructure;

public sealed class CommunityFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store,
    ChannelStore channels, ILogger<CommunityFeature> logger)
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    private static readonly string[] Names = ["starboard", "przypomnienie", "pytaniednia", "role", "biblioteczka", "klub"];
    public static bool IsCommand(string name) => Names.Contains(name);
    private static SlashCommandOptionBuilder Opt(string name, string desc, ApplicationCommandOptionType type = ApplicationCommandOptionType.String, bool required = true) =>
        new SlashCommandOptionBuilder().WithName(name).WithDescription(desc).WithType(type).WithRequired(required);
    private static SlashCommandOptionBuilder Sub(string name, string desc, params SlashCommandOptionBuilder[] opts)
    {
        var b = new SlashCommandOptionBuilder().WithName(name).WithDescription(desc).WithType(ApplicationCommandOptionType.SubCommand);
        foreach (var opt in opts) b.AddOption(opt);
        return b;
    }
    private static SlashCommandBuilder Cmd(string name, string desc, bool admin, params SlashCommandOptionBuilder[] subs)
    {
        var b = new SlashCommandBuilder().WithName(name).WithDescription(desc);
        if (admin) b.WithDefaultMemberPermissions(GuildPermission.ManageGuild);
        foreach (var sub in subs) b.AddOption(sub);
        return b;
    }
    private static SlashCommandOptionBuilder Ch(string name = "kanal") => Opt(name, "Zwykły kanał tekstowy", ApplicationCommandOptionType.Channel);
    private static SlashCommandOptionBuilder Num(string name, string desc) => Opt(name, desc, ApplicationCommandOptionType.Integer);
    private static SlashCommandOptionBuilder Role() => Opt("rola", "Rola zainteresowań", ApplicationCommandOptionType.Role);
    public static SlashCommandOptionBuilder ThreadSettingsCommand() => Sub("settings", "Ustaw nazwę, archiwizację i powitanie",
        Ch(), Opt("nazwa", "Szablon: {user}, {channel}"), Num("minuty", "60, 1440, 4320 lub 10080"),
        Opt("powitanie", "Tekst powitania; pomiń aby wyłączyć", required:false));
    public static IEnumerable<SlashCommandBuilder> Commands()
    {
        yield return Cmd("starboard", "Tablica wyróżnionych wiadomości", true,
            Sub("ustaw", "Wybierz źródło, tablicę i próg", Ch("zrodlo"), Ch("tablica"), Num("prog", "Liczba gwiazdek 1-50")),
            Sub("wylacz", "Wyłącz tablicę"), Sub("status", "Pokaż konfigurację"));
        yield return Cmd("przypomnienie", "Przypomnienia prywatne i kanałowe", false,
            Sub("dodaj", "Przypomnienie przez DM", Num("minuty", "Za ile minut"), Opt("tekst", "Treść")),
            Sub("grupowe", "Przypomnienie na kanale (administracja)", Ch(), Num("minuty", "Za ile minut"), Opt("tekst", "Treść")),
            Sub("lista", "Twoje aktywne przypomnienia"), Sub("anuluj", "Anuluj przypomnienie", Num("id", "Identyfikator")));
        yield return Cmd("pytaniednia", "Codzienne pytania", true,
            Sub("dodaj", "Dodaj pytanie", Opt("tekst", "Treść pytania")), Sub("lista", "Pokaż pulę"),
            Sub("usun", "Usuń pytanie z puli", Num("numer", "Numer z listy")),
            Sub("ustaw", "Publikuj codziennie (czas polski)", Ch(), Opt("godzina", "HH:mm")),
            Sub("wylacz", "Wyłącz automatyczną publikację"));
        yield return Cmd("role", "Role do samodzielnego wyboru", false,
            Sub("dopuszcz", "Dopuść rolę (administracja)", Role()), Sub("zablokuj", "Usuń rolę z listy (administracja)", Role()),
            Sub("wez", "Przypisz sobie rolę", Role()), Sub("oddaj", "Zdejmij sobie rolę", Role()), Sub("lista", "Dostępne role"));
        yield return Cmd("biblioteczka", "Prywatna lista przeczytanych książek", false,
            Sub("dodaj", "Zapisz przeczytaną książkę", Opt("tytul", "Tytuł"), Opt("autor", "Autor"), Num("strony", "Liczba stron")),
            Sub("lista", "Twoje ostatnie książki"), Sub("usun", "Usuń wpis", Num("id", "Identyfikator")),
            Sub("statystyki", "Podsumowanie roczne", Opt("rok", "Rok", ApplicationCommandOptionType.Integer, false)));
        yield return Cmd("klub", "Propozycje i głosowania klubu książki", false,
            Sub("proponuj", "Zaproponuj książkę", Opt("tytul", "Tytuł"), Opt("autor", "Autor")),
            Sub("lista", "Propozycje i wyniki"), Sub("glosuj", "Oddaj lub zmień głos", Num("id", "Numer propozycji")),
            Sub("otworz", "Otwórz głosowanie (administracja)"), Sub("zamknij", "Zamknij głosowanie (administracja)"),
            Sub("reset", "Usuń propozycje i głosy (administracja)"),
            Sub("wydarzenie", "Utwórz wydarzenie Discorda (administracja)", Opt("nazwa", "Nazwa"),
                Opt("start", "RRRR-MM-DD GG:mm +01:00 (podaj offset)"), Num("minuty", "Czas trwania"), Opt("miejsce", "Miejsce lub link")));
    }
    private static object? Arg(SocketSlashCommandDataOption sub, string name) => sub.Options.FirstOrDefault(x => x.Name == name)?.Value;
    private static string Str(SocketSlashCommandDataOption sub, string name) => Arg(sub, name) as string ?? "";
    private static int Int(SocketSlashCommandDataOption sub, string name) => checked(Convert.ToInt32(Arg(sub, name), CultureInfo.InvariantCulture));
    private static string Text(SocketSlashCommandDataOption sub, string name, int max)
    {
        var value = Str(sub, name).Trim();
        if (value.Length == 0 || value.Length > max) throw new ArgumentException($"Pole {name}: wymagane 1–{max} znaków.");
        return value;
    }
    private static int Range(SocketSlashCommandDataOption sub, string name, int min, int max)
    {
        var value = Int(sub, name);
        if (value < min || value > max) throw new ArgumentException($"Pole {name}: zakres {min}–{max}.");
        return value;
    }
    private SocketTextChannel Channel(SocketSlashCommandDataOption sub, string name, SocketGuildUser user, bool send = true)
    {
        if (Arg(sub, name) is not SocketTextChannel ch || ch.GetType() != typeof(SocketTextChannel) || ch.Guild.Id != settings.GuildId ||
            !user.GetPermissions(ch).ViewChannel || !ch.Guild.CurrentUser.GetPermissions(ch).ViewChannel ||
            (send && !ch.Guild.CurrentUser.GetPermissions(ch).SendMessages))
            throw new ArgumentException("Wybierz dostępny zwykły kanał tekstowy z odpowiednimi uprawnieniami bota.");
        return ch;
    }
    private static void Admin(SocketGuildUser user)
    {
        if (!user.GuildPermissions.ManageGuild) throw new ArgumentException("Wymagane uprawnienie Zarządzanie serwerem.");
    }
    private static async Task Reply(SocketSlashCommand cmd, string text)
    {
        // Split without ever pinging users/roles/everyone.
        if (string.IsNullOrWhiteSpace(text)) text = "Brak danych.";
        for (int i = 0; i < text.Length;)
        {
            int length = Math.Min(1900, text.Length - i);
            if (char.IsHighSurrogate(text[i + length - 1]) && i + length < text.Length) length--;
            await cmd.FollowupAsync(text.Substring(i, length), ephemeral:true, allowedMentions:AllowedMentions.None);
            i += length;
        }
    }
    public async Task ConfigureThreadAsync(SocketSlashCommand cmd, SocketSlashCommandDataOption sub)
    {
        if (cmd.User is not SocketGuildUser user) return;
        try
        {
            Admin(user);
            var channel = Channel(sub, "kanal", user);
            if (!channels.Contains(channel.Id)) throw new ArgumentException("Najpierw włącz /autothread enable.");
            var template = Text(sub, "nazwa", 100);
            int minutes = Int(sub, "minuty");
            if (!CommunityRules.ValidArchive(minutes)) throw new ArgumentException("Dozwolone: 60, 1440, 4320, 10080 minut.");
            var welcome = Str(sub, "powitanie").Trim();
            if (welcome.Length > 1500) throw new ArgumentException("Powitanie: maks. 1500 znaków.");
            if (welcome.Length > 0 && !channel.Guild.CurrentUser.GetPermissions(channel).SendMessagesInThreads)
                throw new ArgumentException("Bot potrzebuje Send Messages in Threads.");
            store.Change(d => d.Threads[channel.Id] = new ThreadSettings(template, minutes, welcome));
            await Reply(cmd, $"Zapisano ustawienia <#{channel.Id}>. Nazwa: {template}; archiwizacja: {minutes} min.");
        }
        catch (ArgumentException ex) { await Reply(cmd, ex.Message); }
    }
    public async Task HandleCommandAsync(SocketSlashCommand cmd)
    {
        try
        {
            if (cmd.GuildId != settings.GuildId || cmd.User is not SocketGuildUser user)
            { await cmd.RespondAsync("Komenda niedostępna.", ephemeral:true); return; }
            await cmd.DeferAsync(ephemeral:true);
            var sub = cmd.Data.Options.Single();
            var result = cmd.Data.Name switch
            {
                "starboard" => StarCommand(sub, user),
                "przypomnienie" => ReminderCommand(sub, user),
                "pytaniednia" => DailyCommand(sub, user),
                "role" => await RoleCommand(sub, user),
                "biblioteczka" => BookCommand(sub, user),
                "klub" => await ClubCommand(sub, user),
                _ => "Nieznana komenda."
            };
            await Reply(cmd, result);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException)
        {
            if (cmd.HasResponded) await Reply(cmd, ex is OverflowException ? "Nieprawidłowa liczba." : ex.Message);
            else await cmd.RespondAsync("Nieprawidłowa komenda.", ephemeral:true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Community command {Command} failed", cmd.Data.Name);
            try
            {
                if (cmd.HasResponded) await Reply(cmd, "Nie udało się wykonać komendy. Sprawdź uprawnienia bota.");
                else await cmd.RespondAsync("Błąd komendy.", ephemeral:true);
            }
            catch (Exception responseError) { logger.LogWarning(responseError, "Could not reply"); }
        }
    }
    private string StarCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        Admin(user);
        if (sub.Name == "status") return store.Read(d => d.Starboard is { } s
            ? $"Źródło <#{s.Source}> → <#{s.Target}>, próg {s.Threshold} ⭐" : "Starboard wyłączony.");
        if (sub.Name == "wylacz") { store.Change(d => d.Starboard = null); return "Wyłączono; istniejące posty pozostają."; }
        var source = Channel(sub, "zrodlo", user, false);
        var target = Channel(sub, "tablica", user);
        if (source.Id == target.Id) throw new ArgumentException("Źródło i tablica muszą być różne.");
        if (!source.Guild.CurrentUser.GetPermissions(source).ReadMessageHistory ||
            !target.Guild.CurrentUser.GetPermissions(target).ReadMessageHistory)
            throw new ArgumentException("Bot potrzebuje Read Message History na obu kanałach.");
        var threshold = Range(sub, "prog", 1, 50);
        store.Change(d => { if (d.Starboard?.Target != target.Id || d.Starboard?.Source != source.Id) d.StarPosts.Clear();
            return d.Starboard = new StarSettings(source.Id, target.Id, threshold); });
        return "Starboard włączony. Wybierz źródło o odpowiedniej widoczności; publikujemy wyłącznie link i liczbę gwiazdek.";
    }
    public bool Watches(ulong channel) => store.Read(d => d.Starboard?.Source == channel);
    public async Task RefreshStarboardAsync(ulong channelId, ulong messageId)
    {
        var cfg = store.Read(d => d.Starboard);
        if (cfg is null || cfg.Source != channelId || client.GetChannel(channelId) is not SocketTextChannel source ||
            client.GetChannel(cfg.Target) is not SocketTextChannel target || source.Guild.Id != settings.GuildId ||
            target.Guild.Id != settings.GuildId) return;
        if (await source.GetMessageAsync(messageId) is not IUserMessage msg || msg.Author.IsBot) return;
        var count = msg.Reactions.Where(r => r.Key.Name == "⭐").Sum(r => r.Value.ReactionCount);
        var postId = store.Read(d => d.StarPosts.GetValueOrDefault(messageId));
        var existing = postId == 0 ? null : await target.GetMessageAsync(postId) as IUserMessage;
        if (count < cfg.Threshold)
        {
            if (existing is not null && existing.Author.Id == client.CurrentUser.Id) await existing.DeleteAsync();
            if (postId != 0) store.Change(d => d.StarPosts.Remove(messageId));
            return;
        }
        string text = $"⭐ **{count}** | https://discord.com/channels/{settings.GuildId}/{channelId}/{messageId}";
        if (existing is not null && existing.Author.Id == client.CurrentUser.Id)
            await existing.ModifyAsync(p => { p.Content = text; p.AllowedMentions = AllowedMentions.None; });
        else
        {
            var post = await target.SendMessageAsync(text, allowedMentions:AllowedMentions.None);
            store.Change(d => { if (d.Starboard == cfg) d.StarPosts[messageId] = post.Id; return true; });
        }
    }
    private string ReminderCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        if (sub.Name == "lista") return store.Read(d => string.Join("\n", d.Reminders.Where(x => x.Owner == user.Id)
            .OrderBy(x => x.Due).Select(x => $"#{x.Id} <t:{x.Due.ToUnixTimeSeconds()}:F> — {x.Text}")));
        if (sub.Name == "anuluj") return store.Change(d => CommunityRules.CancelReminder(d, Int(sub,"id"), user.Id,user.GuildPermissions.ManageGuild))
            ? "Anulowano." : "Nie znaleziono przypomnienia.";
        ulong channel = 0;
        if (sub.Name == "grupowe") { Admin(user); channel = Channel(sub,"kanal",user).Id; }
        var due = DateTimeOffset.UtcNow.AddMinutes(Range(sub,"minuty",1,525600));
        var id = store.Change(d => CommunityRules.AddReminder(d,user.Id,channel,due,Text(sub,"tekst",500)));
        return $"Zapisano #{id}, <t:{due.ToUnixTimeSeconds()}:R>. {(channel == 0 ? "Dostaniesz DM (jeśli masz włączone wiadomości prywatne)." : $"Kanał <#{channel}>.")}";
    }
    private string DailyCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        Admin(user);
        switch (sub.Name)
        {
            case "lista": return store.Read(d => string.Join("\n",d.Questions.Select((q,i) => $"{i+1}. {q}")));
            case "dodaj":
                var question = Text(sub,"tekst",500);
                store.Change(d => { if (d.Questions.Count >= 100) throw new ArgumentException("Limit 100 pytań."); d.Questions.Add(question); return true; });
                return "Dodano pytanie.";
            case "usun":
                return store.Change(d => { var i = Int(sub,"numer")-1; if (i < 0 || i >= d.Questions.Count) return false;
                    d.Questions.RemoveAt(i); d.NextQuestion = 0; return true; }) ? "Usunięto." : "Nie znaleziono.";
            case "wylacz": store.Change(d => d.Daily = null); return "Wyłączono.";
            default:
                var ch = Channel(sub,"kanal",user);
                var time = Str(sub,"godzina");
                if (!CommunityRules.TryTime(time,out _)) throw new ArgumentException("Podaj godzinę HH:mm.");
                store.Change(d => d.Daily = new DailySettings(ch.Id,time,d.Daily?.LastDate ?? ""));
                return $"Pytanie dnia: <#{ch.Id}>, {time} (Europe/Warsaw). Dodaj pytania do puli.";
        }
    }
    private async Task<string> RoleCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        if (sub.Name == "lista") return store.Read(d => string.Join("\n",d.Roles.Select(id => user.Guild.GetRole(id)).Where(r => r is not null).Select(r => r!.Name)));
        if (Arg(sub,"rola") is not SocketRole role || role.Id == user.Guild.Id) throw new ArgumentException("Wybierz rolę serwera.");
        var bot = user.Guild.CurrentUser;
        if (sub.Name is "dopuszcz" or "zablokuj")
        {
            Admin(user);
            if (!user.GuildPermissions.ManageRoles) throw new ArgumentException("Wymagane Zarządzanie rolami.");
            if (sub.Name == "zablokuj") { store.Change(d => d.Roles.Remove(role.Id)); return "Usunięto z listy (nie odebrano istniejących ról)."; }
            if (role.Position >= user.Hierarchy) throw new ArgumentException("Rola musi być poniżej Twojej najwyższej roli.");
        }
        if (role.IsManaged || role.Permissions.RawValue != 0 || !bot.GuildPermissions.ManageRoles || role.Position >= bot.Hierarchy)
            throw new ArgumentException("Dopuszczalne są tylko role bez uprawnień, poniżej roli bota. Sprawdź Manage Roles.");
        // Channel permission overrides can grant access even if a role has no guild permissions.
        if (user.Guild.Channels.Any(ch => ch.PermissionOverwrites.Any(o => o.TargetId == role.Id && o.Permissions.AllowValue != 0)))
            throw new ArgumentException("Rola ma uprawnienia nadane w kanale; nie można jej udostępnić.");
        if (sub.Name == "dopuszcz") { store.Change(d => d.Roles.Add(role.Id)); return "Dodano rolę do listy."; }
        if (!store.Read(d => d.Roles.Contains(role.Id))) throw new ArgumentException("Rola nie jest dostępna do samodzielnego wyboru.");
        if (sub.Name == "wez") await user.AddRoleAsync(role); else await user.RemoveRoleAsync(role);
        return "Zaktualizowano Twoje role.";
    }
    private string BookCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        switch (sub.Name)
        {
            case "lista": return store.Read(d => string.Join("\n",d.Books.Where(b => b.Owner == user.Id).OrderByDescending(b=>b.Finished).Take(20)
                .Select(b => $"#{b.Id} {b.Title} — {b.Author} ({b.Pages} s.)")));
            case "usun": return store.Change(d => d.Books.RemoveAll(b => b.Id == Int(sub,"id") && b.Owner == user.Id)) > 0 ? "Usunięto." : "Nie znaleziono.";
            case "statystyki":
                int year = Arg(sub,"rok") is null ? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,Warsaw).Year : Range(sub,"rok",1900,9999);
                var stat = store.Read(d => CommunityRules.Stats(d,user.Id,year));
                return $"📚 {year}: {stat.Count} książek, {stat.Pages} stron.";
            default:
                var id = store.Change(d => { if (d.Books.Count(b=>b.Owner == user.Id) >= 5000) throw new ArgumentException("Limit 5000 wpisów.");
                    int id = d.NextId++; d.Books.Add(new Book(id,user.Id,Text(sub,"tytul",180),Text(sub,"autor",120),Range(sub,"strony",1,30000),
                        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,Warsaw))); return id; });
                return $"Zapisano przeczytaną książkę #{id}.";
        }
    }
    private async Task<string> ClubCommand(SocketSlashCommandDataOption sub, SocketGuildUser user)
    {
        switch (sub.Name)
        {
            case "lista": return store.Read(d => (d.VotingOpen ? "Głosowanie otwarte" : "Głosowanie zamknięte") + "\n" +
                string.Join("\n",d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v=>v==p.Id))
                .Select(p => $"#{p.Id} {p.Title} — {p.Author}: {d.Votes.Values.Count(v=>v==p.Id)} gł.")));
            case "proponuj":
                return store.Change(d => { if (d.VotingOpen) throw new ArgumentException("Głosowanie trwa; lista jest zamknięta.");
                    var title = Text(sub,"tytul",180); var author = Text(sub,"autor",120);
                    if (d.Proposals.Count >= 30 || d.Proposals.Count(p=>p.Owner==user.Id)>=5) throw new ArgumentException("Limit propozycji.");
                    if (d.Proposals.Any(p=>string.Equals(p.Title,title,StringComparison.OrdinalIgnoreCase) && string.Equals(p.Author,author,StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("Ta książka już jest na liście.");
                    int id=d.NextId++; d.Proposals.Add(new Proposal(id,user.Id,title,author)); return $"Dodano propozycję #{id}."; });
            case "glosuj": return store.Change(d=>CommunityRules.Vote(d,user.Id,Int(sub,"id"))) ? "Zapisano Twój głos." : "Głosowanie zamknięte lub brak propozycji.";
            case "otworz":
                Admin(user); return store.Change(d=>{ if (d.Proposals.Count < 2) throw new ArgumentException("Potrzeba co najmniej dwóch propozycji.");
                    if (d.VotingOpen) return "Głosowanie już otwarte."; d.Votes.Clear(); d.VotingOpen=true; return "Otwarto głosowanie."; });
            case "zamknij":
                Admin(user); store.Change(d=>d.VotingOpen=false); return "Zamknięto. Wyniki: /klub lista.";
            case "reset":
                Admin(user); store.Change(d=>{ if (d.VotingOpen) throw new ArgumentException("Najpierw zamknij głosowanie.");
                    d.Proposals.Clear(); d.Votes.Clear(); return true; }); return "Wyczyszczono rundę.";
            default:
                Admin(user);
                if (!CommunityRules.TryDate(Str(sub,"start"),out var start) || start <= DateTimeOffset.UtcNow)
                    throw new ArgumentException("Podaj przyszłą datę: RRRR-MM-DD GG:mm +01:00 (lub właściwy offset).");
                var evt = await user.Guild.CreateEventAsync(Text(sub,"nazwa",100),start,GuildScheduledEventType.External,
                    endTime:start.AddMinutes(Range(sub,"minuty",15,1440)),location:Text(sub,"miejsce",100));
                return $"Utworzono wydarzenie: https://discord.com/events/{user.Guild.Id}/{evt.Id}";
        }
    }
    public async Task RunSchedulerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected && client.GetGuild(settings.GuildId) is not null)
                {
                    var now = DateTimeOffset.UtcNow;
                    foreach (var reminder in store.Read(d=>d.Reminders.Where(r=>r.Due<=now).OrderBy(r=>r.Due).Take(20).ToArray()))
                    {
                        if (!store.Read(d=>d.Reminders.Any(r=>r.Id==reminder.Id))) continue;
                        try
                        {
                            if (reminder.Channel == 0)
                            {
                                var user = await ((IDiscordClient)client).GetUserAsync(reminder.Owner) ?? throw new InvalidOperationException("User unavailable.");
                                await user.SendMessageAsync($"🔔 Przypomnienie: {reminder.Text}",allowedMentions:AllowedMentions.None);
                            }
                            else
                            {
                                if (client.GetChannel(reminder.Channel) is not SocketTextChannel ch || ch.Guild.Id != settings.GuildId)
                                    throw new InvalidOperationException("Channel unavailable.");
                                await ch.SendMessageAsync($"🔔 Przypomnienie: {reminder.Text}",allowedMentions:AllowedMentions.None);
                            }
                            store.Change(d=>d.Reminders.RemoveAll(r=>r.Id==reminder.Id));
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex,"Reminder {Id} delivery failed",reminder.Id);
                            store.Change(d=>{ var i=d.Reminders.FindIndex(r=>r.Id==reminder.Id); if(i<0)return false;
                                if(reminder.Attempts>=2) d.Reminders.RemoveAt(i);
                                else d.Reminders[i]=reminder with { Due=now.AddMinutes(5), Attempts=reminder.Attempts+1 }; return true; });
                        }
                    }
                    var local = TimeZoneInfo.ConvertTime(now,Warsaw);
                    var daily = store.Read(d=>d.Daily);
                    var questions = store.Read(d=>(d.Questions.ToArray(),d.NextQuestion));
                    if(daily is not null && questions.Item1.Length>0 && CommunityRules.DailyDue(daily,local) &&
                        client.GetChannel(daily.Channel) is SocketTextChannel channel && channel.Guild.Id==settings.GuildId)
                    {
                        var idx=questions.Item2 % questions.Item1.Length;
                        await channel.SendMessageAsync("❓ **Pytanie dnia**\n"+questions.Item1[idx],allowedMentions:AllowedMentions.None);
                        store.Change(d=>{ if(d.Daily==daily) { d.Daily=daily with { LastDate=local.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) };
                            d.NextQuestion=idx+1; } return true; });
                    }
                }
            }
            catch (Exception ex) { logger.LogError(ex,"Scheduler tick failed"); }
            await Task.Delay(TimeSpan.FromSeconds(30),ct);
        }
    }
}