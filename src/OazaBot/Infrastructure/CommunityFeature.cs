using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;
namespace OazaBot.Infrastructure;

public sealed class CommunityFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store, LibraryRepository library,
    ChannelStore channels, ILogger<CommunityFeature> logger, PersonalOperationGate? operations = null, ErasureLedger? ledger = null)
{
    private readonly ClubCardPublisher _clubCards = new(store, settings.GuildId);
    private readonly ClubEventPublisher _clubEvents = new(store, settings.GuildId);
    private readonly ClubNoticePublisher _clubNotices = new(store, settings.GuildId);
    internal ClubArchivePublisher ArchivePublisher { get; } = new(store, settings.GuildId);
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
    public sealed record ActionArgs(string Name, IReadOnlyDictionary<string, object?> Values)
    {
        public static ActionArgs From(SocketSlashCommandDataOption sub) => new(sub.Name, sub.Options.ToDictionary(x => x.Name, x => (object?)x.Value));
    }
    private static object? Arg(ActionArgs sub, string name) => sub.Values.GetValueOrDefault(name);
    private static string Str(ActionArgs sub, string name) => Arg(sub, name) as string ?? "";
    private static int Int(ActionArgs sub, string name) => checked(Convert.ToInt32(Arg(sub, name), CultureInfo.InvariantCulture));
    private static string Text(ActionArgs sub, string name, int max)
    {
        var value = Str(sub, name).Trim();
        if (value.Length == 0 || value.Length > max)
            throw new ArgumentException($"Pole {name}: wymagane 1–{max} znaków.");
        return value;
    }
    private static int Range(ActionArgs sub, string name, int min, int max)
    {
        var value = Int(sub, name);
        if (value < min || value > max)
            throw new ArgumentException($"Pole {name}: zakres {min}–{max}.");
        return value;
    }
    private SocketTextChannel Channel(ActionArgs sub, string name, SocketGuildUser user, bool send = true)
    {
        var raw = Arg(sub, name);
        var selected = raw as SocketTextChannel ?? (raw is string value && ulong.TryParse(value.Trim().TrimStart('<', '#').TrimEnd('>'), out var id) ? user.Guild.GetTextChannel(id) : null);
        if (selected is not SocketTextChannel ch || ch.GetType() != typeof(SocketTextChannel) || ch.Guild.Id != settings.GuildId ||
            !user.GetPermissions(ch).ViewChannel || !ch.Guild.CurrentUser.GetPermissions(ch).ViewChannel ||
            (send && !ch.Guild.CurrentUser.GetPermissions(ch).SendMessages))
            throw new ArgumentException("Wybierz dostępny zwykły kanał tekstowy z odpowiednimi uprawnieniami bota.");
        return ch;
    }
    private static void Admin(SocketGuildUser user)
    {
        if (!user.GuildPermissions.ManageGuild)
            throw new ArgumentException("Wymagane uprawnienie Zarządzanie serwerem.");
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
            Admin(user);
            var sub = ActionArgs.From(option);
            var channel = Channel(sub, "kanal", user);
            if (!channels.Contains(channel.Id))
                throw new ArgumentException("Najpierw włącz /autothread enable.");
            var template = Text(sub, "nazwa", 100);
            int minutes = Int(sub, "minuty");
            if (!CommunityRules.ValidArchive(minutes))
                throw new ArgumentException("Dozwolone: 60, 1440, 4320, 10080 minut.");
            var welcome = Str(sub, "powitanie").Trim();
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
            "books" => BookCommand(args, user),
            "reminders" => ReminderCommand(args, user),
            "club" => ClubCommand(args, user),
            "daily" => DailyCommand(args, user),
            _ => throw new ArgumentException("Nieznany moduł.")
        };
    }
    private static DateTimeOffset FutureDate(string text)
    {
        if (!CommunityRules.TryLocalDate(text, Warsaw, out var due) || due <= DateTimeOffset.UtcNow || due > DateTimeOffset.UtcNow.AddYears(1))
            throw new ArgumentException("Podaj przyszłą datę w ciągu roku: RRRR-MM-DD GG:mm (czas polski). Przy zmianie czasu podaj offset +01:00/+02:00.");
        return due;
    }
    private async Task<string> ReminderCommand(ActionArgs sub, SocketGuildUser user)
    {
        if (sub.Name is "lista" or "lista-grupowa")
        {
            bool group = sub.Name == "lista-grupowa";
            if (group)
                Admin(user);
            return store.Read(d => string.Join("\n", d.Reminders.Where(x => group ? x.Channel != 0 : x.Owner == user.Id && x.Channel == 0)
                .OrderBy(x => x.Due).Take(100).Select(x => $"#{x.Id} <t:{x.Due.ToUnixTimeSeconds()}:F> — {x.Text}{(x.Channel == 0 ? "" : $" (<#{x.Channel}>)")}{(x.RepeatMinutes != 0 ? $" [{CommunityRules.RepeatLabel(x.RepeatMinutes)}]" : "")}")));
        }
        if (sub.Name == "anuluj")
            return await store.ChangeAsync(d => CommunityRules.CancelReminder(d, Int(sub, "id"), user.Id, user.GuildPermissions.ManageGuild))
            ? "Anulowano." : "Nie znaleziono przypomnienia.";
        ulong channel = 0;
        if (sub.Name is "grupowe" or "termin-grupowy")
        {
            Admin(user);
            channel = Channel(sub, "kanal", user).Id;
        }
        var due = sub.Name is "termin" or "termin-grupowy" ? FutureDate(Str(sub, "data")) : DateTimeOffset.UtcNow.AddMinutes(Range(sub, "minuty", 1, 525600));
        var repeat = CommunityRules.RepeatInterval(Str(sub, "cykl"));
        var id = await store.ChangeAsync(d => CommunityRules.AddReminder(d, user.Id, channel, due, Text(sub, "tekst", 500), repeat));
        return $"Zapisano #{id}, <t:{due.ToUnixTimeSeconds()}:F> (<t:{due.ToUnixTimeSeconds()}:R>). {(repeat != 0 ? $"Cykl: {CommunityRules.RepeatLabel(repeat)}. " : "")}{(channel == 0 ? "Dostaniesz DM (jeśli masz włączone wiadomości prywatne)." : $"Kanał <#{channel}>.")}";
    }
    private async Task<string> DailyCommand(ActionArgs sub, SocketGuildUser user)
    {
        Admin(user);
        switch (sub.Name)
        {
            case "lista":
                return store.Read(d => string.Join("\n", d.Questions.Select((q, i) => $"{i + 1}. {q}")));
            case "dodaj":
                var question = Text(sub, "tekst", 500);
                await store.ChangeAuditedAsync(user.Id, "Dodano pytanie dnia", "pula", d => { if (d.Questions.Count >= 100) throw new ArgumentException("Limit 100 pytań."); d.Questions.Add(question); return true; });
                return "Dodano pytanie.";
            case "usun":
                return await store.ChangeAuditedAsync(user.Id, "Usunięto pytanie dnia", "pula", d =>
                {
                    var i = Int(sub, "numer") - 1;
                    if (i < 0 || i >= d.Questions.Count)
                        return false;
                    d.Questions.RemoveAt(i);
                    d.NextQuestion = 0;
                    return true;
                }) ? "Usunięto." : "Nie znaleziono.";
            case "wylacz":
                await store.ChangeAuditedAsync<DailySettings?>(user.Id, "Wyłączono pytanie dnia", "harmonogram", d => d.Daily = null);
                return "Wyłączono.";
            default:
                var ch = Channel(sub, "kanal", user);
                var time = Str(sub, "godzina");
                if (!CommunityRules.TryTime(time, out _))
                    throw new ArgumentException("Podaj godzinę HH:mm.");
                await store.ChangeAuditedAsync(user.Id, "Ustawiono pytanie dnia", ch.Id.ToString(), d => d.Daily = new DailySettings(ch.Id, time, d.Daily?.LastDate ?? "", d.Daily?.PublicationRevision ?? 0));
                return $"Pytanie dnia: <#{ch.Id}>, {time} (Europe/Warsaw). Dodaj pytania do puli.";
        }
    }
    private static DateTimeOffset FinishedDate(string text)
    {
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw);
        if (string.IsNullOrWhiteSpace(text))
            return local;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date > DateOnly.FromDateTime(local.DateTime))
            throw new ArgumentException("Data ukończenia: RRRR-MM-DD, nie w przyszłości.");
        var noon = date.ToDateTime(new TimeOnly(12, 0));
        return new DateTimeOffset(noon, Warsaw.GetUtcOffset(noon));
    }
    private static int Year(ActionArgs sub) => Arg(sub, "rok") is null ? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).Year : Range(sub, "rok", 1900, 9999);
    private static string BookLine(Book b) => $"#{b.Id} {b.Title} — {b.Author} | {b.Status} | {(b.Pages > 0 ? $"{(b.Status == "przeczytana" ? b.Pages : b.Progress)}/{b.Pages} s." : "nieznana liczba stron")}{(b.Rating is { } r ? $" | {r}/10" : "")}";
    private async Task<string> BookCommand(ActionArgs sub, SocketGuildUser user)
    {
        switch (sub.Name)
        {
            case "lista":
                var status = Str(sub, "status");
                if (status.Length > 0)
                    status = CommunityRules.BookStatus(status);
                var query = Str(sub, "szukaj");
                int page = Arg(sub, "strona") is null ? 1 : Range(sub, "strona", 1, 500);
                return await library.ReadAsync(user.Id, d =>
                {
                    var books = d.Books.Where(b => b.Owner == user.Id && (status.Length == 0 || b.Status == status) &&
                    (b.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || b.Author.Contains(query, StringComparison.OrdinalIgnoreCase))).OrderByDescending(b => b.Id).ToArray();
                    return $"📚 {books.Length} wpisów • strona {page}/{Math.Max(1, (books.Length + 9) / 10)}\n" + string.Join("\n", books.Skip((page - 1) * 10).Take(10).Select(BookLine));
                });
            case "usun":
                return (await library.ChangeAsync(user.Id, d => d.Books.RemoveAll(b => b.Id == Int(sub, "id") && b.Owner == user.Id))) > 0 ? "Usunięto." : "Nie znaleziono.";
            case "szczegoly":
                {
                    var b = await library.GetAsync(user.Id, Int(sub, "id"));
                    return b is null ? "Nie znaleziono." : BookLine(b) + (b.Status == "przeczytana" ? $"\nUkończono: {(b.Finished == DateTimeOffset.MinValue ? "brak daty" : b.Finished.ToString("yyyy-MM-dd"))}" : "") + (b.Note.Length > 0 ? $"\nNotatka: {b.Note}" : "");
                }
            case "cel":
                var goalYear = Year(sub);
                var goal = Range(sub, "ksiazki", 1, 5000);
                await store.ChangeAsync(d => d.ReadingGoals[CommunityRules.GoalKey(user.Id, goalYear)] = goal);
                return $"Cel {goalYear}: {goal} książek.";
            case "statystyki":
                int year = Year(sub);
                return await library.ReadAsync(user.Id, d =>
                {
                    var stat = CommunityRules.Stats(d, user.Id, year);
                    var own = d.Books.Where(b => b.Owner == user.Id).ToArray();
                    var rated = own.Where(b => b.Status == "przeczytana" && b.Finished.Year == year && b.Rating.HasValue).Select(b => b.Rating!.Value).ToArray();
                    var g = store.Read(core => core.ReadingGoals.GetValueOrDefault(CommunityRules.GoalKey(user.Id, year)));
                    return $"📚 {year}: {stat.Count} książek, {stat.Pages} stron.\nŚrednia ocena: {(rated.Length == 0 ? "—" : rated.Average().ToString("0.0"))}/10\nCzytam: {own.Count(b => b.Status == "czytana")}, planuję: {own.Count(b => b.Status == "planowana")}" + (g > 0 ? $"\nCel: {stat.Count}/{g} ({Math.Round(100.0 * stat.Count / g)}%)" : "");
                });
            case "strony":
            case "status":
            case "postep":
            case "ocena":
                return await library.ChangeAsync(user.Id, d =>
                {
                    int i = d.Books.FindIndex(b => b.Owner == user.Id && b.Id == Int(sub, "id"));
                    if (i < 0)
                        return "Nie znaleziono.";
                    var b = d.Books[i];
                    if (sub.Name == "strony")
                    {
                        var pages = Range(sub, "strony", 1, 30000);
                        b = b with
                        {
                            Pages = pages,
                            Progress = b.Status == "przeczytana" ? pages : Math.Min(b.Progress, pages)
                        };
                    }
                    else if (sub.Name == "status")
                    {
                        var next = CommunityRules.BookStatus(Str(sub, "status"));
                        if (next != "przeczytana" && Str(sub, "data").Length > 0)
                            throw new ArgumentException("Datę podaj tylko dla ukończonej książki.");
                        b = b with
                        {
                            Status = next,
                            Progress = next == "przeczytana" ? b.Pages : next == "planowana" ? 0 : b.Progress,
                            Finished = next == "przeczytana" ? (b.Status == "przeczytana" && Str(sub, "data").Length == 0 ? b.Finished : FinishedDate(Str(sub, "data"))) : b.Finished
                        };
                    }
                    else if (sub.Name == "postep")
                    {
                        if (b.Pages == 0)
                            throw new ArgumentException("Brak liczby stron dla tego wydania. Zmień status zamiast postępu.");
                        var pages = Range(sub, "strony", 0, b.Pages);
                        b = b with
                        {
                            Progress = pages,
                            Status = pages == b.Pages ? "przeczytana" : "czytana",
                            Finished = pages == b.Pages && b.Status != "przeczytana" ? FinishedDate("") : b.Finished
                        };
                    }
                    else
                    {
                        var note = Arg(sub, "notatka") is null ? b.Note : Str(sub, "notatka").Trim();
                        if (note.Length > 1000)
                            throw new ArgumentException("Notatka: maks. 1000 znaków.");
                        b = b with
                        {
                            Rating = Range(sub, "ocena", 1, 10),
                            Note = note
                        };
                    }
                    d.Books[i] = b;
                    return "Zapisano. " + BookLine(b);
                });
            default:
                return await library.ChangeAsync(user.Id, d =>
                {
                    if (d.Books.Count(b => b.Owner == user.Id) >= 5000)
                        throw new ArgumentException("Limit 5000 wpisów.");
                    var title = Text(sub, "tytul", 180);
                    var author = Text(sub, "autor", 120);
                    int pages = Arg(sub, "strony") is null ? 0 : Range(sub, "strony", 1, 30000);
                    var state = Str(sub, "status").Length == 0 ? "przeczytana" : CommunityRules.BookStatus(Str(sub, "status"));
                    if (state != "przeczytana" && Str(sub, "data").Length > 0)
                        throw new ArgumentException("Datę podaj tylko dla ukończonej książki.");
                    int id = d.NextId++;
                    d.Books.Add(new Book(id, user.Id, title, author, pages, FinishedDate(Str(sub, "data")), state, state == "przeczytana" ? pages : 0));
                    return $"Zapisano książkę #{id} ({state}).";
                });
        }
    }
    private void ClubAdmin(SocketGuildUser user)
    {
        if (!FeatureAccessService.CanManageClub(store, user))
            throw new ArgumentException("Wymagana rola organizatora klubu.");
    }
    private async Task<string> ClubCommand(ActionArgs sub, SocketGuildUser user)
    {
        switch (sub.Name)
        {
            case "lista":
                return store.Read(d => { var hidden = d.VotingOpen && d.HideLiveResults && !user.GuildPermissions.ManageGuild; return ClubLifecycle.Label(ClubLifecycle.Phase(d)) + "\n" + string.Join("\n", (hidden ? d.Proposals.OrderBy(p => p.Id) : d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v => v == p.Id))).Select(p => $"#{p.Id} {p.Title} — {p.Author}" + (hidden ? "" : $": {d.Votes.Values.Count(v => v == p.Id)} gł."))); });
            case "proponuj":
                return await store.ChangeAsync(d =>
                {
                    var title = Text(sub, "tytul", 180);
                    var author = Text(sub, "autor", 120);
                    ClubLifecycle.RequireProposal(d, user.Id, title, author);
                    int id = d.NextId++;
                    d.Proposals.Add(new Proposal(id, user.Id, title, author));
                    return $"Dodano propozycję #{id}.";
                });
            case "glosuj":
                return await store.ChangeAsync(d => CommunityRules.Vote(d, user.Id, Int(sub, "id"))) ? "Zapisano Twój głos." : "Głosowanie zamknięte lub brak propozycji.";
            case "otworz":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Otwarcie głosowania", "klub", d =>
                {
                    if (d.Proposals.Count < 2)
                        throw new ArgumentException("Potrzeba co najmniej dwóch propozycji.");
                    if (d.VotingOpen)
                        return "Głosowanie już otwarte.";
                    ClubLifecycle.CheckRound(d, Str(sub, "round"));
                    ClubLifecycle.Open(d, Str(sub, "nazwa").Length == 0 ? "Klub książki" : Text(sub, "nazwa", 100), Str(sub, "koniec").Length == 0 ? null : FutureDate(Str(sub, "koniec")));
                    return "Otwarto głosowanie. Opublikuj /klub-komendy karta.";
                });
            case "zamknij":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Zamknięto głosowanie", "klub", d => { ClubLifecycle.CheckRound(d, Str(sub, "round")); return CommunityRules.CloseVoting(d, DateTimeOffset.UtcNow); }) ? "Zamknięto. Wyniki: /klub-komendy wyniki." : "Głosowanie już zamknięte.";
            case "ankieta-termin":
                ClubAdmin(user);
                await store.ChangeAuditedAsync(user.Id, "Otwarcie ankiety terminów", "klub", d =>
                {
                    if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)user).RoleIds, FeatureAccessService.IsAdmin(user), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                        throw new ArgumentException("Brak uprawnień.");
                    ClubMeetingPollRules.Create(d, Text(sub, "terminy", 500), Warsaw, DateTimeOffset.UtcNow);
                    return true;
                });
                return "Otwarto ankietę. Uczestnicy mogą wybrać terminy w /klub.";
            case "archiwum-odzyskaj":
                Admin(user);
                if (!ulong.TryParse(Str(sub, "wiadomosc"), out var archiveMessageId) || archiveMessageId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await ArchivePublisher.RecoverAsync(user, archiveMessageId, false);
            case "archiwum-zwolnij":
                Admin(user);
                if (Str(sub, "potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź kanał i wpisz USUŃ.");
                return await ArchivePublisher.RecoverAsync(user, 0, true);
            case "archiwum-dodaj":
                ClubAdmin(user);
                var archived = await store.ChangeAuditedAsync(user.Id, "Dodano starszą lekturę", "klub", d =>
                {
                    if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)user).RoleIds, FeatureAccessService.IsAdmin(user), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                        throw new ArgumentException("Brak uprawnień.");
                    return ClubArchiveRules.Import(d, Text(sub, "tytul", 180), Text(sub, "autor", 120), Text(sub, "miesiac", 7), Str(sub, "okladka"));
                });
                return $"Dodano do archiwum: {archived.Title}.";
            case "ogloszenie-spotkania":
                ClubAdmin(user);
                return await _clubNotices.PublishAsync(user.Guild, user, ClubNoticeKind.Announcement);
            case "odzyskaj-ogloszenie":
                Admin(user);
                if (!ulong.TryParse(Str(sub, "wiadomosc"), out var noticeId) || noticeId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await _clubNotices.RecoverAsync(user, noticeId, false);
            case "zwolnij-ogloszenie":
                Admin(user);
                if (Str(sub, "potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź kanał i wpisz USUŃ.");
                return await _clubNotices.RecoverAsync(user, 0, true);
            case "karta-miesiaca":
                ClubAdmin(user);
                return await _clubCards.PublishAsync(user.Guild, user);
            case "odzyskaj-karte":
                Admin(user);
                if (!ulong.TryParse(Str(sub, "wiadomosc"), out var messageId) || messageId == 0)
                    throw new ArgumentException("Podaj ID wiadomości.");
                return await _clubCards.RecoverAsync(user, messageId, false);
            case "zwolnij-karte":
                Admin(user);
                if (Str(sub, "potwierdz") != "USUŃ")
                    throw new ArgumentException("Najpierw sprawdź kanał i wpisz USUŃ.");
                return await _clubCards.RecoverAsync(user, 0, true);
            case "karta":
                Admin(user);
                var target = Channel(sub, "kanal", user);
                var snapshot = store.Read(d => d);
                if (!snapshot.VotingOpen || (snapshot.VotingDeadline is { } end && end <= DateTimeOffset.UtcNow))
                    throw new ArgumentException("Najpierw otwórz głosowanie.");
                var component = new ComponentBuilder();
                int row = 0;
                foreach (var group in snapshot.Proposals.Chunk(25))
                {
                    var menu = new SelectMenuBuilder().WithCustomId("clubvote:" + snapshot.RoundId + ":" + row).WithPlaceholder("Wybierz książkę");
                    foreach (var p in group)
                        menu.AddOption(Clip(p.Title, 100), p.Id.ToString(CultureInfo.InvariantCulture), Clip(p.Author, 100));
                    component.WithSelectMenu(menu, row: row++);
                }
                var header = $"📖 **{snapshot.RoundName}**\nWybierz książkę. Możesz zmienić głos aż do zamknięcia." + (snapshot.VotingDeadline is { } limit ? $"\nKoniec: <t:{limit.ToUnixTimeSeconds()}:F>" : "");
                await target.SendMessageAsync(header, components: component.Build(), allowedMentions: AllowedMentions.None);
                await store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, user.Id, "Publikacja głosowania", target.Id.ToString()); return true; });
                return "Opublikowano kartę.";
            case "wyniki":
                Admin(user);
                var resultChannel = Channel(sub, "kanal", user);
                var lines = store.Read(d => { if (d.VotingOpen && d.HideLiveResults) throw new ArgumentException("Wyniki są ukryte do zakończenia głosowania."); return new[] { $"📊 **{d.RoundName} — {(d.VotingOpen ? "wyniki w trakcie" : "wyniki końcowe")}**" }.Concat(d.Proposals.OrderByDescending(p => d.Votes.Values.Count(v => v == p.Id)).Select(p => $"#{p.Id} {p.Title} — {p.Author}: {d.Votes.Values.Count(v => v == p.Id)} gł.")).ToArray(); });
                foreach (var chunk in lines.Chunk(5))
                    await resultChannel.SendMessageAsync(string.Join("\n", chunk), allowedMentions: AllowedMentions.None);
                await store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, user.Id, "Publikacja wyników", resultChannel.Id.ToString()); return true; });
                return "Opublikowano wyniki.";
            case "historia":
                return store.Read(d => string.Join("\n", d.ClubHistory.TakeLast(10).Reverse().Select(r => $"{r.Closed:yyyy-MM-dd} — {r.Name}: " + string.Join(", ", r.Proposals.Where(p => r.Counts.Values.DefaultIfEmpty(0).Max() > 0 && r.Counts.GetValueOrDefault(p.Id) == r.Counts.Values.DefaultIfEmpty(0).Max()).Select(p => p.Title).DefaultIfEmpty("brak głosów")))));
            case "wycofaj":
                return await store.ChangeAsync(d => { return ClubLifecycle.RemoveProposal(d, Int(sub, "id"), user.Id, false); }) ? "Wycofano." : "Nie znaleziono.";
            case "moderuj":
                ClubAdmin(user);
                return await store.ChangeAuditedAsync(user.Id, "Moderacja propozycji", "klub", d => ClubLifecycle.RemoveProposal(d, Int(sub, "id"), user.Id, true)) ? "Usunięto propozycję." : "Nie znaleziono propozycji.";
            case "reset":
                ClubAdmin(user);
                await store.ChangeAuditedAsync(user.Id, "Nowa runda", "klub", d => { ClubLifecycle.CheckRound(d, Str(sub, "round")); ClubLifecycle.NewRound(d); return true; });
                return "Rozpoczęto zbieranie nowych propozycji. Aktualna lektura i historia pozostają.";
            case "dyskusja":
                Admin(user);
                var discussion = Channel(sub, "kanal", user, false);
                await store.ChangeAuditedAsync(user.Id, "Kanał dyskusji", discussion.Id.ToString(), d => { d.ClubDiscussionChannel = discussion.Id; return true; });
                return "Ustawiono kanał dyskusji.";
            case "wydarzenie":
                Admin(user);
                return await _clubEvents.PublishAsync(user, false, Text(sub, "nazwa", 100), Str(sub, "start"), Range(sub, "minuty", 15, 1440), Text(sub, "miejsce", 100), Warsaw);
            case "wydarzenie-glosowe":
                ClubAdmin(user);
                return await _clubEvents.PublishAsync(user, true, Str(sub, "nazwa"), Str(sub, "start"), Range(sub, "minuty", 15, 1440), "", Warsaw);
            case "odzyskaj-wydarzenie":
                Admin(user);
                if (!ulong.TryParse(Str(sub, "wydarzenie"), out var eventId) || eventId == 0)
                    throw new ArgumentException("Podaj ID wydarzenia.");
                return await _clubEvents.RecoverAsync(user, eventId, false);
            case "zwolnij-wydarzenie":
                Admin(user);
                if (Str(sub, "potwierdz") != "USUŃ")
                    throw new ArgumentException("Sprawdź, czy wydarzenie nie zostało utworzone, i wpisz USUŃ.");
                return await _clubEvents.RecoverAsync(user, 0, true);
            case "odlacz-wydarzenie":
                Admin(user);
                if (Str(sub, "potwierdz") != "ODŁĄCZ")
                    throw new ArgumentException("Wpisz ODŁĄCZ. Operacja nie usuwa wydarzenia z Discorda.");
                return await _clubEvents.DetachAsync(user);
            default:
                throw new ArgumentException("Nieznana operacja klubu.");
        }
    }
    private static string Clip(string value, int max) => value.Length <= max ? value : value[..(char.IsHighSurrogate(value[max - 1]) ? max - 1 : max)];
    public async Task HandleVoteMenuAsync(SocketMessageComponent component)
    {
        try
        {
            if (component.GuildId != settings.GuildId || component.User is not SocketGuildUser ||
                component.Data.Values.Count() != 1 || !int.TryParse(component.Data.Values.Single(), out int id))
            {
                await component.RespondAsync("Nieprawidłowy głos.", ephemeral: true);
                return;
            }
            var round = component.Data.CustomId.Split(':');
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync(ephemeral: true));
            bool ok = await store.ChangeAsync(d => round.Length == 3 && round[1] == d.RoundId && CommunityRules.Vote(d, component.User.Id, id));
            await component.FollowupAsync(ok ? "Zapisano Twój głos." : "To głosowanie już nie jest aktywne.", ephemeral: true);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Club vote interaction failed"); try { if (component.HasResponded) await component.FollowupAsync("Nie udało się zapisać głosu.", ephemeral: true); else await component.RespondAsync("Nie udało się zapisać głosu.", ephemeral: true); } catch (Exception responseError) { logger.LogWarning(responseError, "Vote reply failed"); } }
    }
    public async Task<string> PublishDailyNowAsync(SocketGuildUser user)
    {
        Admin(user);
        var schedule = store.DailySchedule();
        if (schedule.Settings is not { } daily || schedule.Questions.Length == 0)
            throw new ArgumentException("Ustaw kanał i dodaj pytania.");
        var channel = user.Guild.GetTextChannel(daily.Channel);
        if (channel is null || !user.GetPermissions(channel).ViewChannel || !user.Guild.CurrentUser.GetPermissions(channel).SendMessages)
            throw new ArgumentException("Kanał niedostępny.");

        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw);
        var question = await store.ChangeAsync(d => CommunityRules.ReserveDailyQuestion(d, daily, schedule.Questions, schedule.Next, local, manual: true));
        if (question is null)
            throw new ArgumentException("Harmonogram lub pula pytań zmieniły się. Otwórz panel ponownie.");

        try
        {
            await channel.SendMessageAsync("❓ **Pytanie dnia**\n" + question, allowedMentions: AllowedMentions.None);
            return "Opublikowano pytanie.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Manual daily question delivery could not be confirmed");
            return "Nie potwierdzono publikacji. Sprawdź kanał przed kolejną wysyłką; pytanie zostało już zarezerwowane.";
        }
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
            var owner = component.User.Id;
            if (p[0] == "remdm")
            {
                if (!int.TryParse(p[1], out var id) || p[2] is not ("done" or "15" or "60" or "1440"))
                    throw new ArgumentException("Nieprawidłowa operacja.");
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                if (p[2] != "done")
                {
                    var reminderMember = await client.Rest.GetGuildUserAsync(settings.GuildId, owner);
                    if (reminderMember is null)
                        throw new ArgumentException("Nie jesteś już członkiem serwera.");
                    FeatureAccessService.Require(store.ReadAccess(), Feature.Reminders, (IGuildUser)reminderMember);
                }
                var result = await store.ChangeAsync(d =>
                {
                    var item = d.ReminderDeliveries.FirstOrDefault(x => x.Id == id && x.Owner == owner && x.Expires > DateTimeOffset.UtcNow);
                    if (item is null)
                        throw new ArgumentException("Przypomnienie zostało już obsłużone lub wygasło.");
                    if (p[2] != "done")
                    {
                        if (ReleaseAccessRules.SessionId(item.Text, item.ReadingSessionId) is not null)
                            throw new ArgumentException("Przypomnienia Czytanek mają stały termin; nie można ich odkładać.");
                        CommunityRules.AddReminder(d, owner, 0, DateTimeOffset.UtcNow.AddMinutes(int.Parse(p[2])), item.Text);
                    }
                    d.ReminderDeliveries.Remove(item);
                    return p[2] == "done" ? "✓ Wykonane." : $"🔔 Odłożono o {p[2]} min.";
                });
                await component.ModifyOriginalResponseAsync(m => { m.Content = component.Message.Content + "\n\n" + result; m.Components = new ComponentBuilder().Build(); m.AllowedMentions = AllowedMentions.None; });
                return;
            }
            if (p[0] != "clubdm")
                throw new ArgumentException("Nieznana operacja.");
            if (p[2] == "unsubscribe")
            {
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                await store.ChangeAsync(d => { d.ClubPending.Remove(owner); return d.ClubSubscribers.Remove(owner); });
                await component.ModifyOriginalResponseAsync(m => { m.Content = "Wyłączono powiadomienia klubu."; m.Components = new ComponentBuilder().Build(); });
                return;
            }
            var guild = client.GetGuild(settings.GuildId);
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var member = guild is null ? null : await client.Rest.GetGuildUserAsync(settings.GuildId, owner);
            if (member is null)
                throw new ArgumentException("Nie jesteś już członkiem serwera.");
            FeatureAccessService.Require(store.ReadAccess(), Feature.BookClub, (IGuildUser)member);
            var ok = int.TryParse(component.Data.Values.SingleOrDefault(), out var proposal) && await store.ChangeAsync(d => d.Integrations.Club.ClubDm && d.ClubSubscribers.Contains(owner) && d.RoundId == p[1] && CommunityRules.Vote(d, owner, proposal));
            await component.FollowupAsync(ok ? "✓ Zapisano Twój głos." : "Głosowanie nie jest już dostępne.", ephemeral: true);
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
    private async Task NotifyClubAsync(DateTimeOffset now, CancellationToken ct)
    {
        var snapshot = store.ClubDelivery(now);
        if (snapshot is null)
            return;
        var guild = client.GetGuild(settings.GuildId);
        if (guild is null)
            return;
        if (snapshot.NeedsEnqueue)
            await store.ChangeAsync(d =>
            {
                if (!d.Integrations.Club.ClubDm || !d.VotingOpen || d.RoundId != snapshot.RoundId)
                    return false;
                foreach (var owner in d.ClubSubscribers.Where(id => d.ClubNotified.GetValueOrDefault(id) != d.RoundId))
                    if (!d.ClubPending.TryGetValue(owner, out var job) || job.RoundId != d.RoundId)
                        d.ClubPending[owner] = new(d.RoundId, owner, 0, now);
                return true;
            });
        var pending = store.PendingClub(now, 50);
        await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (job, token) =>
        {
            using var lease = operations?.TryEnter(job.Owner);
            if (operations is not null && lease is null || ledger?.HasPending(settings.GuildId, job.Owner, store) == true || !store.ClubJobCurrent(job, DateTimeOffset.UtcNow))
                return;
            bool sent = false;
            bool memberMissing = false;
            try
            {
                if (await client.Rest.GetGuildUserAsync(settings.GuildId, job.Owner) is not { } member || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.BookClub, (IGuildUser)member).Allowed)
                {
                    memberMissing = true;
                }
                else
                {
                    var buttons = new ComponentBuilder();
                    int row = 0;
                    foreach (var group in snapshot.Proposals.Chunk(25))
                    {
                        var menu = new SelectMenuBuilder().WithCustomId($"clubdm:{settings.GuildId}:{job.RoundId}:{row}").WithPlaceholder("Wybierz lekturę");
                        foreach (var proposal in group)
                            menu.AddOption(Clip(proposal.Title, 100), proposal.Id.ToString(), Clip(proposal.Author, 100));
                        buttons.WithSelectMenu(menu, row: row++);
                    }
                    buttons.WithButton("Wyłącz powiadomienia", $"clubdm:{settings.GuildId}:{job.RoundId}:unsubscribe", ButtonStyle.Secondary, row: row);
                    await member.SendMessageAsync($"📖 **{guild.Name} • {snapshot.RoundName}**\nGłosowanie klubu książki jest otwarte. Możesz zmienić głos aż do zamknięcia.", components: buttons.Build(), allowedMentions: AllowedMentions.None);
                    sent = true;
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Club DM delivery failed, attempt {Attempt}", job.Attempts + 1); }
            await store.ChangeAsync(d =>
            {
                if (d.ClubPending.GetValueOrDefault(job.Owner) != job)
                    return false;
                if (sent || memberMissing || job.Attempts >= 2)
                {
                    d.ClubPending.Remove(job.Owner);
                    d.ClubNotified[job.Owner] = job.RoundId;
                }
                else
                    d.ClubPending[job.Owner] = job with
                    {
                        Attempts = job.Attempts + 1,
                        Due = DateTimeOffset.UtcNow.AddMinutes(job.Attempts == 0 ? 1 : 5)
                    };
                return true;
            });
        });
    }
    public async Task RunClubSchedulerAsync(CancellationToken ct)
    {
        var nextCardRefresh = DateTimeOffset.MinValue;
        var nextNoticeCheck = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected)
                {
                    var now = DateTimeOffset.UtcNow;
                    if (now >= nextCardRefresh)
                    {
                        nextCardRefresh = now.AddMinutes(1);
                        if (client.GetGuild(settings.GuildId) is { } guild && store.ReadIntegrations().Club.CanPublish(true) && ClubCardRules.Current(store.ReadIntegrations()) is not null)
                        {
                            try
                            {
                                await _clubCards.PublishAsync(guild, ct: ct);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch (Exception ex) { logger.LogWarning(ex, "Club card refresh failed"); }
                        }
                    }
                    if (now >= nextNoticeCheck)
                    {
                        nextNoticeCheck = now.AddMinutes(1);
                        if (client.GetGuild(settings.GuildId) is { } noticeGuild && store.Read(d => d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && d.Meeting is { } m && m.BookId == d.CurrentClubBook?.Id && d.Integrations.Get(IntegrationSlot.ClubAnnouncements) != 0 && d.Integrations.PendingClubNotice is null && ClubNoticeRules.Published(d.Integrations, m.EventId, ClubNoticeKind.Reminder) is null && ClubNoticeRules.Due(d.Integrations.Club, m.Start, now)))
                        {
                            try
                            {
                                await _clubNotices.PublishAsync(noticeGuild, null, ClubNoticeKind.Reminder, ct);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch (Exception ex) { logger.LogWarning(ex, "Club meeting reminder failed"); }
                        }
                    }
                    await NotifyClubAsync(now, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Club notification worker failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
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
                    if (store.ExpiredDeliveries(now))
                        await store.ChangeAsync(d => d.ReminderDeliveries.RemoveAll(x => x.Expires <= now));
                    if (store.VotingExpired(now))
                        await store.ChangeAsync(d => d.VotingOpen && d.VotingDeadline is { } end && end <= now && CommunityRules.CloseVoting(d, now));
                    var due = store.DueReminders(now, 50);
                    await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (reminder, token) =>
                    {
                        using var lease = operations?.TryEnter(reminder.Owner);
                        if (operations is not null && lease is null || ledger?.HasPending(settings.GuildId, reminder.Owner, store) == true || !store.ReminderCurrent(reminder))
                            return;
                        bool reservationStarted = false;
                        try
                        {
                            var currentPolicy = store.ReadAccess();
                            if (currentPolicy.Mode(Feature.Reminders) == AccessMode.Disabled)
                                return;
                            var guild = client.GetGuild(settings.GuildId) ?? throw new InvalidOperationException("Guild unavailable.");
                            IGuildUser? user = reminder.Channel != 0 || currentPolicy.Mode(Feature.Reminders) != AccessMode.Everyone ? await client.Rest.GetGuildUserAsync(settings.GuildId, reminder.Owner) : await ((IGuild)guild).GetUserAsync(reminder.Owner, CacheMode.AllowDownload);
                            if (user is null || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, user).Allowed || reminder.Channel != 0 && !FeatureAccessService.IsAdmin(user))
                            {
                                await store.ChangeAsync(d => { var i = d.Reminders.FindIndex(r => r == reminder); if (i >= 0) d.Reminders[i] = reminder with { Paused = true }; return true; });
                                return;
                            }
                            if (!store.ReminderCurrent(reminder))
                                return;
                            var sessionId = ReleaseAccessRules.SessionId(reminder.Text, reminder.ReadingSessionId);
                            if (sessionId is not null)
                            {
                                var member = guild.GetUser(reminder.Owner);
                                bool Visible(ulong id) => member is not null && guild.GetTextChannel(id) is { } ch && member.GetPermissions(ch).ViewChannel && member.GetPermissions(ch).ReadMessageHistory && guild.CurrentUser.GetPermissions(ch).ViewChannel && guild.CurrentUser.GetPermissions(ch).ReadMessageHistory;
                                if (member is null || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, (IGuildUser)member).Allowed || !ReleaseAccessRules.SessionReminderAllowed(store.ReadIntegrations(), sessionId, DateTimeOffset.UtcNow, Visible))
                                {
                                    await store.ChangeAsync(d => d.Reminders.RemoveAll(x => x == reminder));
                                    return;
                                }
                            }
                            // Resolve the destination before consuming the occurrence.
                            SocketTextChannel? channel = null;
                            if (reminder.Channel != 0)
                            {
                                channel = client.GetChannel(reminder.Channel) as SocketTextChannel;
                                if (channel is null || channel.Guild.Id != settings.GuildId)
                                    throw new InvalidOperationException("Channel unavailable.");
                            }

                            // Commit the schedule advance and DM action together before sending.
                            // After this boundary, never retry this occurrence automatically.
                            reservationStarted = true;
                            var reservation = await store.ChangeAsync(d => CommunityRules.ReserveReminder(d, reminder, now, sessionId), token);
                            if (reservation is null)
                                return;

                            if (channel is null)
                            {
                                var deliveryId = reservation.DeliveryId;
                                var buttons = new ComponentBuilder()
                                    .WithButton("Wykonane", $"remdm:{settings.GuildId}:{deliveryId}:done", ButtonStyle.Success);
                                if (sessionId is null)
                                    buttons.WithButton("Odłóż o 15 min", $"remdm:{settings.GuildId}:{deliveryId}:15", ButtonStyle.Secondary)
                                        .WithButton("Odłóż o godzinę", $"remdm:{settings.GuildId}:{deliveryId}:60", ButtonStyle.Secondary)
                                        .WithButton("Odłóż o dobę", $"remdm:{settings.GuildId}:{deliveryId}:1440", ButtonStyle.Secondary);

                                await user.SendMessageAsync($"🔔 Przypomnienie ({guild.Name}): {reminder.Text}", components: buttons.Build(), allowedMentions: AllowedMentions.None);
                            }
                            else
                            {
                                await channel.SendMessageAsync($"🔔 Przypomnienie: {reminder.Text}", allowedMentions: AllowedMentions.None);
                            }
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            if (reservationStarted)
                            {
                                // A send may already have reached Discord. Preserve the DM action
                                // and committed schedule; retrying could deliver a duplicate.
                                logger.LogWarning(ex, "Reminder {Id} reservation or send did not complete normally; no explicit retry", reminder.Id);
                                return;
                            }

                            logger.LogWarning(ex, "Reminder {Id} preparation failed", reminder.Id);
                            await store.ChangeAsync(d =>
                            {
                                var i = d.Reminders.FindIndex(r => r.Id == reminder.Id);
                                if (i < 0 || d.Reminders[i] != reminder)
                                    return false;
                                if (reminder.Attempts >= 2)
                                {
                                    var next = CommunityRules.NextReminder(reminder, now);
                                    if (next is null)
                                        d.Reminders.RemoveAt(i);
                                    else
                                        d.Reminders[i] = next;
                                }
                                else
                                    d.Reminders[i] = reminder with
                                    {
                                        Due = now.AddMinutes(5),
                                        Attempts = reminder.Attempts + 1
                                    };
                                return true;
                            });
                        }
                    });
                    var local = TimeZoneInfo.ConvertTime(now, Warsaw);
                    var schedule = store.DailySchedule();
                    var daily = schedule.Settings;
                    if (daily is not null && schedule.Questions.Length > 0 && CommunityRules.DailyDue(daily, local) &&
                        client.GetChannel(daily.Channel) is SocketTextChannel channel && channel.Guild.Id == settings.GuildId &&
                        channel.Guild.CurrentUser.GetPermissions(channel).SendMessages)
                    {
                        var question = await store.ChangeAsync(d => CommunityRules.ReserveDailyQuestion(d, daily, schedule.Questions, schedule.Next, local, manual: false), ct);
                        if (question is not null)
                        {
                            try
                            {
                                await channel.SendMessageAsync("❓ **Pytanie dnia**\n" + question, allowedMentions: AllowedMentions.None);
                            }
                            catch (Exception ex)
                            {
                                logger.LogWarning(ex, "Scheduled daily question delivery could not be confirmed; no explicit retry");
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { logger.LogError(ex, "Scheduler tick failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
