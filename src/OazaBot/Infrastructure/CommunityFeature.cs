using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;
using OazaBot.Features.DailyQuestions;
using OazaBot.Features.Reminders;
using OazaBot.Features.Library;
namespace OazaBot.Infrastructure;

public sealed class CommunityFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store, LibraryRepository library,
    ChannelStore channels, ILogger<CommunityFeature> logger, PersonalOperationGate? operations = null, ErasureLedger? ledger = null)
{
    private readonly LibraryFeature _library = new(store, library);
    private readonly ReminderFeature _reminders = new(client, settings, store, logger, operations, ledger);
    private readonly DailyQuestionFeature _daily = new(client, settings, store, logger);
    private readonly BookClubFeature _club = new(client, settings, store, logger, operations, ledger);
    internal ClubArchivePublisher ArchivePublisher => _club.ArchivePublisher;
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    private static readonly string[] Names = ["przypomnienie", "pytaniednia", "ksiazki", "klub-komendy"];
    public static bool IsCommand(string name) => Names.Contains(name);
    private static SlashCommandOptionBuilder Opt(string name, string desc, ApplicationCommandOptionType type = ApplicationCommandOptionType.String, bool required = true) =>
        new SlashCommandOptionBuilder().WithName(name).WithDescription(desc).WithType(type).WithRequired(required);
    private static SlashCommandOptionBuilder Sub(string name, string desc, params SlashCommandOptionBuilder[] opts)
    {
        var b = new SlashCommandOptionBuilder().WithName(name).WithDescription(desc).WithType(ApplicationCommandOptionType.SubCommand);
        foreach (var opt in opts)
            b.AddOption(opt);
        return b;
    }
    private static SlashCommandBuilder Cmd(string name, string desc, bool admin, params SlashCommandOptionBuilder[] subs)
    {
        var b = new SlashCommandBuilder().WithName(name).WithDescription(desc);
        if (admin)
            b.WithDefaultMemberPermissions(GuildPermission.ManageGuild);
        foreach (var sub in subs)
            b.AddOption(sub);
        return b;
    }
    private static SlashCommandOptionBuilder Ch(string name = "kanal") => Opt(name, "Zwykły kanał tekstowy", ApplicationCommandOptionType.Channel);
    private static SlashCommandOptionBuilder Num(string name, string desc) => Opt(name, desc, ApplicationCommandOptionType.Integer);
    public static SlashCommandOptionBuilder ThreadSettingsCommand() => Sub("settings", "Ustaw nazwę, archiwizację i powitanie",
        Ch(), Opt("nazwa", "Szablon: {user}, {channel}"), Num("minuty", "60, 1440, 4320 lub 10080"),
        Opt("powitanie", "Tekst powitania; pomiń aby wyłączyć", required: false));
    public static IEnumerable<SlashCommandBuilder> Commands()
    {
        yield return Cmd("przypomnienie", "Przypomnienia prywatne i kanałowe", false,
            Sub("dodaj", "Przypomnienie przez DM", Num("minuty", "Za ile minut"), Opt("tekst", "Treść"), Opt("cykl", "raz / codziennie / cotygodniowo", required: false)),
            Sub("grupowe", "Przypomnienie na kanale (administracja)", Ch(), Num("minuty", "Za ile minut"), Opt("tekst", "Treść"), Opt("cykl", "raz / codziennie / cotygodniowo", required: false)),
            Sub("termin", "Przypomnienie na datę", Opt("data", "RRRR-MM-DD GG:mm (czas polski)"), Opt("tekst", "Treść"), Opt("cykl", "raz / codziennie / cotygodniowo", required: false)),
            Sub("termin-grupowy", "Przypomnienie na kanale na datę", Ch(), Opt("data", "RRRR-MM-DD GG:mm (czas polski)"), Opt("tekst", "Treść"), Opt("cykl", "raz / codziennie / cotygodniowo", required: false)),
            Sub("lista", "Twoje aktywne przypomnienia"), Sub("lista-grupowa", "Przypomnienia kanałowe (administracja)"),
            Sub("anuluj", "Anuluj przypomnienie", Num("id", "Identyfikator")));
        yield return Cmd("pytaniednia", "Codzienne pytania", true,
            Sub("dodaj", "Dodaj pytanie", Opt("tekst", "Treść pytania")), Sub("lista", "Pokaż pulę"),
            Sub("usun", "Usuń pytanie z puli", Num("numer", "Numer z listy")),
            Sub("ustaw", "Publikuj codziennie (czas polski)", Ch(), Opt("godzina", "HH:mm")),
            Sub("wylacz", "Wyłącz automatyczną publikację"));
        yield return Cmd("ksiazki", "Twoja prywatna biblioteczka", false,
            Sub("dodaj", "Zapisz książkę", Opt("tytul", "Tytuł"), Opt("autor", "Autor"), Opt("strony", "Liczba stron (opcjonalnie)", ApplicationCommandOptionType.Integer, false), Opt("status", "planowana / czytana / przeczytana / porzucona", required: false), Opt("data", "Data ukończenia RRRR-MM-DD", required: false)),
            Sub("lista", "Lista książek z filtrami", Opt("status", "Filtr statusu", required: false), Opt("szukaj", "Tytuł lub autor", required: false), Opt("strona", "Strona wyników", ApplicationCommandOptionType.Integer, false)),
            Sub("status", "Zmień status", Num("id", "ID książki"), Opt("status", "Nowy status"), Opt("data", "Data ukończenia RRRR-MM-DD", required: false)),
            Sub("postep", "Zapisz przeczytane strony", Num("id", "ID książki"), Num("strony", "Przeczytane strony")),
            Sub("ocena", "Oceń książkę", Num("id", "ID książki"), Num("ocena", "Ocena 1–10"), Opt("notatka", "Prywatna notatka", required: false)),
            Sub("szczegoly", "Pokaż szczegóły wpisu", Num("id", "ID książki")),
            Sub("usun", "Usuń wpis", Num("id", "Identyfikator")),
            Sub("cel", "Ustaw roczny cel czytelniczy", Num("ksiazki", "Liczba książek"), Opt("rok", "Rok", ApplicationCommandOptionType.Integer, false)),
            Sub("statystyki", "Podsumowanie roczne", Opt("rok", "Rok", ApplicationCommandOptionType.Integer, false)));
        yield return Cmd("klub-komendy", "Propozycje i głosowania klubu książki", false,
            Sub("proponuj", "Zaproponuj książkę", Opt("tytul", "Tytuł"), Opt("autor", "Autor")),
            Sub("lista", "Propozycje i wyniki"), Sub("glosuj", "Oddaj lub zmień głos", Num("id", "Numer propozycji")),
            Sub("otworz", "Otwórz głosowanie (administracja)", Opt("nazwa", "Nazwa rundy", required: false), Opt("koniec", "RRRR-MM-DD GG:mm (czas polski)", required: false)),
            Sub("karta", "Opublikuj interaktywną kartę głosowania", Ch()),
            Sub("karta-miesiaca", "Opublikuj lub odśwież kartę aktualnej lektury"),
            Sub("ogloszenie-spotkania", "Opublikuj ogłoszenie o spotkaniu"),
            Sub("odzyskaj-ogloszenie", "Przypisz wiadomość po przerwanym zapisie", Opt("wiadomosc", "ID wiadomości bota")),
            Sub("zwolnij-ogloszenie", "Zwolnij rezerwację po sprawdzeniu kanału", Opt("potwierdz", "Wpisz USUŃ po sprawdzeniu, że nie wysłano wiadomości")),
            Sub("odzyskaj-karte", "Odzyskaj kartę po przerwanej publikacji", Opt("wiadomosc", "ID wiadomości bota")),
            Sub("zwolnij-karte", "Zwolnij rezerwację po sprawdzeniu kanału", Opt("potwierdz", "Wpisz USUŃ po sprawdzeniu, że nie ma nowej karty")),
            Sub("wyniki", "Opublikuj aktualne wyniki", Ch()), Sub("historia", "Ostatnie zakończone rundy"),
            Sub("wycofaj", "Wycofaj własną propozycję przed głosowaniem", Num("id", "Numer propozycji")),
            Sub("zamknij", "Zamknij głosowanie (administracja)"),
            Sub("reset", "Rozpocznij nową rundę (administracja)"),
            Sub("moderuj", "Usuń propozycję przed głosowaniem (administracja)", Num("id", "Numer propozycji")),
            Sub("dyskusja", "Ustaw kanał dyskusji (administracja)", Ch()),
            Sub("wydarzenie-glosowe", "Utwórz spotkanie w skonfigurowanym kanale głosowym", Num("minuty", "Czas trwania"), Opt("nazwa", "Nazwa", required: false), Opt("start", "Termin; pomiń jeśli zatwierdzono ankietę", required: false)),
            Sub("odzyskaj-wydarzenie", "Przypisz wydarzenie po przerwanym zapisie", Opt("wydarzenie", "ID wydarzenia bota")),
            Sub("zwolnij-wydarzenie", "Zwolnij rezerwację po sprawdzeniu Discorda", Opt("potwierdz", "Wpisz USUŃ po sprawdzeniu, że nie utworzono wydarzenia")),
            Sub("odlacz-wydarzenie", "Odłącz poprzednie wydarzenie (nie usuwa go z Discorda)", Opt("potwierdz", "Wpisz ODŁĄCZ")),
            Sub("wydarzenie", "Utwórz wydarzenie Discorda (administracja)", Opt("nazwa", "Nazwa"),
                Opt("start", "RRRR-MM-DD GG:mm +01:00 (podaj offset)"), Num("minuty", "Czas trwania"), Opt("miejsce", "Miejsce lub link")));
    }
    private static async Task Reply(SocketSlashCommand cmd, string text)
    {
        // Split without ever pinging users/roles/everyone.
        if (string.IsNullOrWhiteSpace(text))
            text = "Brak danych.";
        for (int i = 0; i < text.Length;)
        {
            int length = Math.Min(1900, text.Length - i);
            if (char.IsHighSurrogate(text[i + length - 1]) && i + length < text.Length)
                length--;
            await cmd.FollowupAsync(text.Substring(i, length), ephemeral: true, allowedMentions: AllowedMentions.None);
            i += length;
        }
    }
    public async Task ConfigureThreadAsync(SocketSlashCommand cmd, SocketSlashCommandDataOption option)
    {
        if (cmd.User is not SocketGuildUser user)
            return;
        try
        {
            GuildInteractionGuards.RequireAdmin(user);
            var sub = ActionArgs.From(option);
            var channel = GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId);
            if (!channels.Contains(channel.Id))
                throw new ArgumentException("Najpierw włącz /autothread enable.");
            var template = sub.RequiredText("nazwa", 100);
            int minutes = sub.IntValue("minuty");
            if (!CommunityRules.ValidArchive(minutes))
                throw new ArgumentException("Dozwolone: 60, 1440, 4320, 10080 minut.");
            var welcome = sub.StringValue("powitanie").Trim();
            if (welcome.Length > 1500)
                throw new ArgumentException("Powitanie: maks. 1500 znaków.");
            if (welcome.Length > 0 && !channel.Guild.CurrentUser.GetPermissions(channel).SendMessagesInThreads)
                throw new ArgumentException("Bot potrzebuje Send Messages in Threads.");
            await store.ChangeAuditedAsync(user.Id, "Ustawienia wątków", channel.Id.ToString(), d => d.Threads[channel.Id] = new ThreadSettings(template, minutes, welcome));
            await Reply(cmd, $"Zapisano ustawienia <#{channel.Id}>. Nazwa: {template}; archiwizacja: {minutes} min.");
        }
        catch (ArgumentException ex) { await Reply(cmd, ex.Message); }
    }
    public async Task HandleCommandAsync(SocketSlashCommand cmd)
    {
        try
        {
            if (cmd.GuildId != settings.GuildId || cmd.User is not SocketGuildUser user)
            {
                await cmd.RespondAsync("Komenda niedostępna.", ephemeral: true);
                return;
            }
            await InteractionTelemetry.ObserveAsync(cmd, cmd.DeferAsync(ephemeral: true));
            var sub = ActionArgs.From(cmd.Data.Options.Single());
            var result = cmd.Data.Name switch
            {
                "przypomnienie" => await ExecutePanelAsync("reminders", sub, user),
                "pytaniednia" => await ExecutePanelAsync("daily", sub, user),
                "ksiazki" => await ExecutePanelAsync("books", sub, user),
                "klub-komendy" => await ExecutePanelAsync("club", sub, user),
                _ => "Nieznana komenda."
            };
            await Reply(cmd, result);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException)
        {
            if (cmd.HasResponded)
                await Reply(cmd, ex is OverflowException ? "Nieprawidłowa liczba." : ex.Message);
            else
                await cmd.RespondAsync("Nieprawidłowa komenda.", ephemeral: true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Community command {Command} failed", cmd.Data.Name);
            try
            {
                if (cmd.HasResponded)
                    await Reply(cmd, "Nie udało się wykonać komendy. Sprawdź uprawnienia bota.");
                else
                    await cmd.RespondAsync("Błąd komendy.", ephemeral: true);
            }
            catch (Exception responseError) { logger.LogWarning(responseError, "Could not reply"); }
        }
    }
    public Task<string> ExecutePanelAsync(string module, ActionArgs args, SocketGuildUser user)
    {
        if (user.Guild.Id != settings.GuildId)
            throw new ArgumentException("Brak dostępu.");
        OperationAccess operation = module switch
        {
            "books" => new(true, Feature.Library),
            "reminders" => new(true, Feature.Reminders),
            "club" => new(true, Feature.BookClub),
            "daily" => new(true, null, true),
            _ => default
        };
        var decision = FeatureAccessService.Authorize(store.ReadAccess(), operation, ((IGuildUser)user).RoleIds, FeatureAccessService.IsAdmin(user));
        if (!decision.Allowed)
            throw new ArgumentException(decision.Message);
        return module switch
        {
            "books" => _library.ExecuteAsync(args, user.Id),
            "reminders" => ReminderCommand(args, user),
            "club" => _club.ExecuteAsync(args, user),
            "daily" => DailyCommand(args, user),
            _ => throw new ArgumentException("Nieznany moduł.")
        };
    }
    private Task<string> ReminderCommand(ActionArgs sub, SocketGuildUser user)
    {
        if (sub.Name is "lista" or "lista-grupowa")
        {
            bool group = sub.Name == "lista-grupowa";
            if (group)
                GuildInteractionGuards.RequireAdmin(user);
            return Task.FromResult(_reminders.List(user.Id, group));
        }
        if (sub.Name == "anuluj")
            return _reminders.CancelAsync(user.Id, sub.IntValue("id"), user.GuildPermissions.ManageGuild);
        ulong channel = 0;
        if (sub.Name is "grupowe" or "termin-grupowy")
        {
            GuildInteractionGuards.RequireAdmin(user);
            channel = GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId).Id;
        }
        var due = sub.Name is "termin" or "termin-grupowy" ? CommunityRules.RequireFutureDate(sub.StringValue("data"), Warsaw) : DateTimeOffset.UtcNow.AddMinutes(sub.IntInRange("minuty", 1, 525600));
        var repeat = CommunityRules.RepeatInterval(sub.StringValue("cykl"));
        return _reminders.AddAsync(user.Id, channel, due, sub.RequiredText("tekst", 500), repeat);
    }
    private Task<string> DailyCommand(ActionArgs sub, SocketGuildUser user)
    {
        GuildInteractionGuards.RequireAdmin(user);
        return sub.Name switch
        {
            "lista" => Task.FromResult(_daily.List()),
            "dodaj" => _daily.AddAsync(user.Id, sub.RequiredText("tekst", 500)),
            "usun" => _daily.RemoveAsync(user.Id, sub.IntValue("numer")),
            "wylacz" => _daily.DisableAsync(user.Id),
            _ => _daily.ConfigureAsync(user.Id, GuildInteractionGuards.RequireTextChannel(sub, "kanal", user, settings.GuildId).Id, sub.StringValue("godzina"))
        };
    }
    public Task HandleVoteMenuAsync(SocketMessageComponent component) => _club.HandleVoteMenuAsync(component);
    public Task<string> PublishDailyNowAsync(SocketGuildUser user)
    {
        GuildInteractionGuards.RequireAdmin(user);
        return _daily.PublishNowAsync(user);
    }
    public async Task HandleDmAsync(SocketMessageComponent component)
    {
        try
        {
            var p = component.Data.CustomId.Split(':');
            if (p.Length == 4 && p[1] == settings.GuildId.ToString(CultureInfo.InvariantCulture))
                p = [p[0], p[2], p[3]];
            if (component.GuildId is not null || p.Length != 3)
                throw new ArgumentException("Nieprawidłowa wiadomość.");
            if (p[0] == "remdm")
            {
                await _reminders.HandleDmAsync(component, p[1], p[2]);
                return;
            }
            if (p[0] != "clubdm")
                throw new ArgumentException("Nieznana operacja.");
            await _club.HandleDmAsync(component, p[1], p[2]);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "DM interaction failed");
            var msg = ex is ArgumentException or InvalidOperationException ? ex.Message : "Nie udało się wykonać operacji.";
            try
            {
                if (component.HasResponded)
                    await component.FollowupAsync(msg, ephemeral: true);
                else
                    await component.RespondAsync(msg, ephemeral: true);
            }
            catch (Exception reply) { logger.LogWarning(reply, "DM reply failed"); }
        }
    }
    public Task RunClubSchedulerAsync(CancellationToken ct) => _club.RunSchedulerAsync(ct);

    public async Task RunSchedulerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected && client.GetGuild(settings.GuildId) is not null)
                {
                    var now = DateTimeOffset.UtcNow;
                    await _reminders.RemoveExpiredDeliveriesAsync(now);
                    await _club.CloseExpiredVotingAsync(now);
                    await _reminders.DeliverDueAsync(now, ct);
                    await _daily.PublishScheduledAsync(now, ct);
                }
            }
            catch (Exception ex) { logger.LogError(ex, "Scheduler tick failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
