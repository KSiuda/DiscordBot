using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Reflection;
using OazaBot.Hosting;
using OazaBot.Infrastructure;
using OazaBot.Features.Library.Interactions;

namespace OazaBot.Web.Documentation;

// Only the explicitly embedded, reviewed Markdown guides are exposed. No filesystem browsing,
// user data, configuration values, runtime guild state or operator authorization changes.
public static class DocumentationSite
{
    private sealed record Guide(string Slug, string Label, string File, string Summary);
    private sealed record Section(string Id, string Heading, string Source, int LegacyIndex);
    private static readonly Guide[] Guides = [
        new("installation","Instalacja na Discordzie","installation-guide.md","Zaproszenie, autoryzacja serwera i konfiguracja."),
        new("start","Pierwsze kroki","quickstart.md","Zacznij korzystać w kilka minut."),
        new("hosting","Operator i hosting","hosting-guide.md","Pierwsze wdrożenie, HTTPS, konto operatora."),
        new("operator","Panel operatora","operator-dashboard.md","Logowanie, serwery i bezpieczna obsługa."),
        new("privacy","Prywatność","privacy-guide.md","Zgody, eksport i usuwanie danych."),
        new("privacy-policy","Polityka prywatności","privacy-policy.md","Informacja o przetwarzaniu danych osobowych."),
        new("terms","Regulamin","terms-of-service.md","Warunki korzystania z OazaBota."),
        new("faq","FAQ","faq.md","Rozwiązywanie problemów."),
        new("recipes","Gotowe konfiguracje","recipes.md","Minimalny bot, klub i pełna społeczność."),
        new("runbook","Procedury awaryjne","runbook.md","Monitoring i reakcja na awarie."),
        new("changelog","Historia zmian","changelog.md","Najważniejsze zmiany w OazaBocie."),
        new("library","Biblioteczka","module-library.md","Prowadź półki, zapisuj postęp, oceny i cele."),
        new("reminders","Przypomnienia","module-reminders.md","Ustaw własne terminy i cykliczne przypomnienia."),
        new("club","Klub książki","module-club.md","Proponuj lektury, głosuj i planuj spotkania."),
        new("profile","Profile czytelnicze","module-profile.md","Stwórz wizytówkę i sam zdecyduj, co udostępniasz."),
        new("buddyread","Buddy Read","module-buddyread.md","Czytaj razem z innymi i dziel się postępem."),
        new("bingo","Bingo","module-bingo.md","Wypełniaj plansze książkami i pobieraj grafikę."),
        new("challenges","Wyzwania","module-challenges.md","Realizuj indywidualne i grupowe cele."),
        new("contests","Konkursy literackie","module-contests.md","Odkrywaj nabory literackie i ich terminy."),
        new("statistics","Statystyki społeczności","module-statistics.md","Poznaj zbiorcze statystyki i trendy czytelnicze."),
        new("tbr","Wybór następnej lektury","module-tbr.md","Losuj z TBR i Pick My Next Read: wylosuj lekturę lub poproś innych o pomoc w wyborze."),
        new("discovery","Odkrywaj Oazę","module-discovery.md","Znajdź dyskusje, wspólne lektury i miejsca społeczności."),
        new("events","Wydarzenia czytelnicze","module-events.md","Odkrywaj wspólne inicjatywy czytelnicze."),
        new("automation","Automatyzacje","module-automation.md","Twórz wątki automatycznie i konfiguruj pytania dnia."),
        new("reader","Pełny przewodnik czytelnika","user-guide.md","Biblioteczka, klub, wspólne lektury i prywatność."),
        new("administrator","Administrator i organizator","admin-guide.md","Role, istniejące kanały, opcjonalne moduły i cykl klubu."),
        new("technical","Techniczna i hosting","technical-guide.md","Konfiguracja, CI/CD, bezpieczeństwo, kopie i odtwarzanie."),
        new("acceptance","Testy akceptacyjne","acceptance-1.0.md","Scenariusze testów na Discordzie przed wydaniem 1.0.")
    ];
    private static readonly Lazy<Dictionary<string, string>> Documents = new(() => Guides.ToDictionary(g => g.Slug, g =>
    {
        using var stream = typeof(DocumentationSite).Assembly.GetManifestResourceStream("OazaBot.Docs." + g.File)
            ?? throw new InvalidOperationException("Missing documentation resource: " + g.File);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }));
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
    private static string[] Lines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    private static Section[] Sections(string markdown)
    {
        var list = new List<Section>();
        var body = new StringBuilder();
        string heading = "Wprowadzenie";
        bool code = false;
        void Flush()
        {
            if (body.Length > 0)
            {
                var root = Regex.Replace(Normalize(heading), "[^a-z0-9]+", "-").Trim('-');
                if (root.Length == 0)
                    root = "sekcja";
                var id = root;
                int n = 2;
                while (list.Any(x => x.Id == id))
                    id = root + "-" + n++;
                list.Add(new(id, heading, body.ToString(), list.Count + 1));
                body.Clear();
            }
        }
        foreach (var line in Lines(markdown))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                code = !code;
                body.AppendLine(line);
                continue;
            }
            if (!code && line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                heading = line[3..];
                continue;
            }
            if (!code && line.StartsWith("# ", StringComparison.Ordinal))
                continue;
            body.AppendLine(line);
        }
        Flush();
        return list.ToArray();
    }
    private static readonly Regex InlineTokens = new(@"\[([^\]\r\n]+)\]\(([^\s)]+)\)|`([^`\r\n]+)`|\*\*([^*\r\n]+)\*\*", RegexOptions.CultureInvariant);
    private static bool SafeLink(string url) => url.StartsWith("/", StringComparison.Ordinal) && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') ||
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0 && uri.IsDefaultPort && (uri.Host == "github.com" || uri.Host == "help.monsterasp.net" || uri.Host == "oazabot.runasp.net" || uri.Host == "www.monsterasp.net" || uri.Host == "discord.com" || uri.Host == "policies.google.com");
    private static string Inline(string value)
    {
        var b = new StringBuilder();
        int last = 0;
        foreach (Match m in InlineTokens.Matches(value))
        {
            b.Append(E(value[last..m.Index]));
            if (m.Groups[1].Success && SafeLink(m.Groups[2].Value))
                b.Append("<a href=\"").Append(E(m.Groups[2].Value)).Append("\">").Append(E(m.Groups[1].Value)).Append("</a>");
            else if (m.Groups[3].Success)
                b.Append("<code>").Append(E(m.Groups[3].Value)).Append("</code>");
            else if (m.Groups[4].Success)
                b.Append("<strong>").Append(E(m.Groups[4].Value)).Append("</strong>");
            else
                b.Append(E(m.Value));
            last = m.Index + m.Length;
        }
        return b.Append(E(value[last..])).ToString();
    }
    // A deliberately small Markdown subset used by the bundled guides; raw HTML is escaped.
    public static string RenderMarkdown(string markdown)
    {
        var b = new StringBuilder();
        var para = new List<string>();
        string? list = null;
        bool code = false;
        void Paragraph()
        {
            if (para.Count == 0)
                return;
            b.Append("<p>").Append(Inline(string.Join(" ", para))).Append("</p>");
            para.Clear();
        }
        void CloseList()
        {
            if (list is null)
                return;
            b.Append("</").Append(list).Append('>');
            list = null;
        }
        var lines = Lines(markdown);
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!code && line.TrimStart().StartsWith('|') && i + 1 < lines.Length && Regex.IsMatch(lines[i + 1], @"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)+\|?\s*$"))
            {
                Paragraph();
                CloseList();
                string[] Cells(string row) => row.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray();
                var headers = Cells(line);
                b.Append("<div class=\"table-scroll\"><table><thead><tr>");
                foreach (var cell in headers)
                    b.Append("<th scope=\"col\">").Append(Inline(cell)).Append("</th>");
                b.Append("</tr></thead><tbody>");
                i += 2;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|'))
                {
                    var cells = Cells(lines[i]);
                    b.Append("<tr>");
                    for (int k = 0; k < headers.Length; k++)
                        b.Append("<td>").Append(Inline(k < cells.Length ? cells[k] : "")).Append("</td>");
                    b.Append("</tr>");
                    i++;
                }
                b.Append("</tbody></table></div>");
                i--;
                continue;
            }
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                Paragraph();
                CloseList();
                b.Append(code ? "</code></pre>" : "<pre><code>");
                code = !code;
                continue;
            }
            if (code)
            {
                b.Append(E(line)).Append('\n');
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                Paragraph();
                CloseList();
                continue;
            }
            if (line.StartsWith("<!-- preview:", StringComparison.Ordinal) && line.EndsWith(" -->", StringComparison.Ordinal))
            {
                Paragraph();
                CloseList();
                b.Append(Preview(line[13..^4]));
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                Paragraph();
                CloseList();
                b.Append("<h3>").Append(Inline(line[4..])).Append("</h3>");
                continue;
            }
            var ordered = Regex.Match(line, @"^\d+\. ");
            var kind = line.StartsWith("- ", StringComparison.Ordinal) ? "ul" : ordered.Success ? "ol" : null;
            if (kind is not null)
            {
                Paragraph();
                if (list != kind)
                {
                    CloseList();
                    list = kind;
                    b.Append('<').Append(kind).Append('>');
                }
                var content = line[(kind == "ul" ? 2 : ordered.Length)..];
                b.Append("<li>").Append(Inline(content)).Append("</li>");
                continue;
            }
            CloseList();
            para.Add(line);
        }
        if (code)
            b.Append("</code></pre>");
        Paragraph();
        CloseList();
        return b.ToString();
    }
    private static string Preview(string key)
    {
        var (title, description, buttons) = key switch
        {
            "home" => ("🌴 OazaBot", "Wybierz interesującą Cię funkcję.", new[] { "Biblioteczka", "Przypomnienia", "Klub książki", "Odkrywaj Oazę", "Prywatność", "Zamknij" }),
            "library" => ("📚 Biblioteczka", "Przeczytane: 12 • Czytam: 2 • Planowane: 18", new[] { "Dodaj z katalogu", "Przeglądaj książki", "Losuj z TBR", "Pick My Next Read" }),
            "discovery" => ("🌴 Odkrywaj Oazę", "Twoje lektury w Oazie • miejsca na Oazie", new[] { "Mój profil", "Dyskusje do moich lektur", "Miejsca na Oazie", "Wspólne lektury", "Statystyki Oazy", "Wydarzenia czytelnicze" }),
            "settings" => ("⚙️ Opcjonalne funkcje", "Wybierz kategorię.", OptionSections.All.Select(x => x.Label).ToArray()),
            _ => ("", "", Array.Empty<string>())
        };
        if (buttons.Length == 0)
            return "";
        return "<figure class=\"preview\"><div class=\"mock\"><div class=\"mock-head\"><span class=\"avatar\" aria-hidden=\"true\">🌴</span><strong>OazaBot</strong><small>APP</small></div><div class=\"mock-card\"><h3>" + E(title) + "</h3><p>" + E(description) + "</p><div class=\"mock-actions\">" + string.Join("", buttons.Select(x => "<span>" + E(x) + "</span>")) + "</div></div></div><figcaption>Schemat poglądowy na podstawie kodu; nie jest zrzutem ekranu Discorda. Przykładowe dane, przyciski nie są aktywne. Widoczność zależy od konfiguracji.</figcaption></figure>";
    }
    private static string Link(string slug, string label) => "<a href=\"/docs/" + E(slug) + "\">" + E(label) + "</a>";
    private static string Settings()
    {
        var b = new StringBuilder("<h1>Referencja ustawień</h1><p>Aktualne definicje z kodu aplikacji, nie konfiguracja konkretnego serwera. Wszystkie wartości są wartościami domyślnymi dla nowej konfiguracji.</p>");
        var defaults = new ClubOptions();
        foreach (var category in OptionSections.All)
        {
            b.Append("<h2>").Append(E(category.Label)).Append("</h2><dl class=\"settings\">");
            foreach (var option in ClubOptions.Definitions.Where(x => category.Options.Contains(x.Option)))
                b.Append("<dt>").Append(E(option.Label)).Append("</dt><dd>").Append(E(defaults.Label(option))).Append(option.Numeric ? " (0–" + option.Maximum + ")" : "").Append("<br>Wymaga: ").Append(E(FeatureDependencies.RequirementText(option.Option))).Append("</dd>");
            b.Append("</dl>");
        }
        b.Append("<h2>Integracje</h2><p>Wskaż istniejące kanały i role. Samo przypisanie nie publikuje wiadomości.</p><dl class=\"settings\">");
        foreach (var x in ServerIntegrationRules.Definitions)
        {
            var kind = x.Kind switch
            {
                IntegrationKind.Text => "Kanał tekstowy",
                IntegrationKind.Forum => "Forum",
                IntegrationKind.Voice => "Kanał głosowy",
                IntegrationKind.Role => "Rola",
                _ => "—"
            };
            b.Append("<dt>").Append(E(x.Label)).Append("</dt><dd>").Append(E(kind)).Append("</dd>");
        }
        return b.Append("</dl>").ToString();
    }
    private static string Normalize(string value)
    {
        var b = new StringBuilder();
        foreach (var c in value.ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                b.Append(c);
        return b.ToString();
    }
    private static string[] Words(string value) => Regex.Matches(Normalize(value), @"[\p{L}\p{N}]+").Select(x => x.Value).ToArray();
    private static readonly string[][] Synonyms = [["tbr", "planowane", "losuj"], ["buddyread", "buddy", "wspolne"], ["haslo", "hash", "logowanie"], ["watek", "watki", "autothread"], ["przypomnienie", "przypomnienia", "dm"], ["backup", "kopia", "kopie"], ["bingo", "plansza"]];
    private static bool Near(string a, string b)
    {
        if (a.Length < 4 || b.Length < 4 || Math.Abs(a.Length - b.Length) > 1)
            return false;
        int i = 0, j = 0, errors = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }
            if (++errors > 1)
                return false;
            if (a.Length >= b.Length)
                i++;
            if (b.Length >= a.Length)
                j++;
        }
        return errors + (a.Length - i) + (b.Length - j) <= 1;
    }
    private static int Score(string[] words, string title, string body)
    {
        var top = Words(title);
        var all = Words(body);
        int score = 0;
        foreach (var word in words)
        {
            var alternatives = Synonyms.FirstOrDefault(g => g.Contains(word)) ?? [word];
            int Match(string[] source) => source.Contains(word) ? 5 : source.Any(x => alternatives.Contains(x)) ? 3 : source.Any(x => word.Length >= 3 && x.StartsWith(word, StringComparison.Ordinal)) ? 2 : source.Any(x => Near(word, x)) ? 1 : 0;
            var t = Match(top);
            var a = Match(all);
            if (t == 0 && a == 0)
                return 0;
            score += t * 4 + a;
        }
        return score;
    }
    private static IEnumerable<(string Name, string Description)> CommandDefinitions() =>
        new[] { DiscordBotService.AutoThreadCommand() }.Concat(CommunityFeature.Commands()).Concat(PanelFeature.Commands()).Concat(CatalogFeature.Commands()).Concat(SocialFeature.Commands()).Append(AccessPanel.Command()).Append(PrivacyFeature.Command()).Append(PrivacyFeature.PanelCommand()).Select(b => (b.Name, b.Description)).Distinct().OrderBy(x => x.Name);
    private static string Commands()
    {
        var b = new StringBuilder("<h1>Lista komend</h1><p>Definicje komend slash z kodu rejestracji, nie lista aktywnych komend konkretnego serwera. Domyślna konfiguracja nie udostępnia modułów czytelnikom; administrator może je udostępnić zgodnie z regułami.</p><div class=\"table-scroll\"><table><thead><tr><th>Komenda</th><th>Opis</th><th>Domyślny dostęp</th></tr></thead><tbody>");
        foreach (var x in CommandDefinitions())
        {
            var audience = FeatureDependencies.Audience(x.Name, new FeaturePolicy(), new ServerIntegrations());
            var label = audience switch
            {
                CommandAudience.Administration => "Zarządzanie serwerem (domyślnie)",
                CommandAudience.Members => "Członkowie",
                _ => "Zależna od konfiguracji"
            };
            b.Append("<tr><td><code>/").Append(E(x.Name)).Append("</code></td><td>").Append(E(x.Description)).Append("</td><td>").Append(E(label)).Append("</td></tr>");
        }
        b.Append("</tbody></table></div><h2>Komendy kontekstowe wiadomości</h2><p>Na skonfigurowanym forum, przy odpowiednich opcjach i Biblioteczce: ").Append(E(string.Join(" · ", new[] { PanelFeature.ConnectedBookCommand().Name, PanelFeature.ViewConnectedBookCommand().Name, PanelFeature.PublishConnectedBookCommand().Name }))).Append(".</p>");
        var features = Enum.GetValues<Feature>();
        b.Append("<h2 id=\"zaleznosci\">Zależności modułów — dla administratorów</h2><p>Wymagania wszystkich modułów muszą być spełnione jednocześnie.</p>");
        foreach (var parent in features)
        {
            var children = features.Where(f => FeatureDependencies.Parents(f).Contains(parent)).ToArray();
            if (children.Length == 0)
                continue;
            b.Append("<div class=\"dependency\"><strong>").Append(E(FeatureAccessService.Label(parent))).Append("</strong><span> ↓ wymagany przez</span><ul>");
            foreach (var child in children)
                b.Append("<li>").Append(E(FeatureAccessService.Label(child))).Append("</li>");
            b.Append("</ul></div>");
        }
        b.Append("<h2>Pełna lista modułów</h2><p>Domyślnie wszystkie dziesięć modułów: Tylko administracja (Manage Server). Dostęp można rozszerzyć na wybrane role (wystarczy jedna z maks. 25), a poza klubem także na wszystkich. Wyłączenie obejmuje również administrację. Natywne uprawnienia komend Discorda ustawia administrator.</p><dl class=\"settings\">");
        foreach (var f in features)
        {
            var parents = FeatureDependencies.Parents(f);
            b.Append("<dt>").Append(E(FeatureAccessService.Label(f))).Append("</dt><dd>").Append(parents.Length == 0 ? "Brak modułu nadrzędnego" : E(string.Join(", ", parents.Select(FeatureAccessService.Label)))).Append("</dd>");
        }
        return b.Append("</dl><p>Przypomnienia o konkursach wymagają Przypomnień; nie jest to warunek przeglądania konkursów. Dodatkowe opcje i kanały: <a href=\"/docs/settings\">referencja ustawień</a>. Role i uprawnienia: <a href=\"/docs/administrator\">administracja</a>.</p>").ToString();
    }
    private static string Search(string raw)
    {
        var q = raw.Trim();
        if (q.Length > 100)
            q = q[..100];
        var words = Words(q).Take(12).ToArray();
        var results = new List<(string Url, string Label, string Heading, int Score)>();
        void Add(string url, string label, string heading, string body)
        {
            var score = Score(words, label + " " + heading, body);
            if (score > 0 && words.Length > 0)
                results.Add((url, label, heading, score));
        }
        foreach (var g in Guides)
            foreach (var section in Sections(Documents.Value[g.Slug]))
                Add("/docs/" + g.Slug + "#" + section.Id, g.Label, section.Heading, section.Source);
        foreach (var x in ClubOptions.Definitions)
            Add("/docs/settings", "Ustawienia", x.Label, FeatureDependencies.RequirementText(x.Option));
        foreach (var x in ServerIntegrationRules.Definitions)
            Add("/docs/settings", "Integracje", x.Label, "");
        foreach (var x in CommandDefinitions())
            Add("/docs/commands", "Komendy", "/" + x.Name, x.Description);
        var b = new StringBuilder("<h1>Wyszukiwanie w instrukcjach</h1><p>Wyniki dla: <strong>" + E(q) + "</strong></p><div class=\"results\">");
        foreach (var x in results.OrderByDescending(x => x.Score).ThenBy(x => x.Heading).Take(40))
            b.Append("<a class=\"result\" href=\"").Append(E(x.Url)).Append("\"><small>").Append(E(x.Label)).Append("</small><strong>").Append(E(x.Heading)).Append("</strong></a>");
        if (results.Count == 0)
            b.Append("<p>Brak wyników. Spróbuj krótszego hasła albo wybierz przewodnik.</p>");
        return b.Append("</div>").ToString();
    }
    private static bool IsModule(Guide g) => g.File.StartsWith("module-", StringComparison.Ordinal);
    private static string Tiles(IEnumerable<Guide> guides) => "<div class=\"cards\">" + string.Join("", guides.Select(g => "<a class=\"tile\" href=\"/docs/" + g.Slug + "\"><h2>" + E(g.Label) + "</h2><p>" + E(g.Summary) + "</p><span>Czytaj przewodnik →</span></a>")) + "</div>";
    private static string BuildInfo()
    {
        var assembly = typeof(DocumentationSite).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "nieznana";
        var date = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "DocumentationBuildUtc")?.Value ?? "nieznana";
        return "<span class=\"build\">Kompilacja (nie wydanie): " + E(version) + " · UTC " + E(date) + "</span>";
    }
    private static IEnumerable<Guide> Pick(params string[] slugs) => slugs.Select(slug => Guides.Single(g => g.Slug == slug));
    private static string FeatureGroup(string title, params string[] slugs) => "<section class=\"feature-group\"><h2>" + E(title) + "</h2>" + Tiles(Pick(slugs)) + "</section>";
    private static string FeatureCatalog(bool includeAdministration) =>
        FeatureGroup("Moje czytanie", "library", "reminders", "tbr", "profile") +
        FeatureGroup("Czytanie w społeczności", "club", "buddyread", "discovery", "statistics") +
        FeatureGroup("Wyzwania i wydarzenia", "bingo", "challenges", "contests", "events") +
        (includeAdministration ? "<section class=\"feature-group\"><h2>Zarządzanie społecznością</h2><p>Narzędzia dla administratorów serwera.</p>" + Tiles(Pick("automation")) + "<div class=\"cards\"><a class=\"tile\" href=\"/docs/administrator#role-i-dostep\"><h2>Role i uprawnienia</h2><p>Wybierz, kto może korzystać z poszczególnych funkcji.</p><span>Czytaj przewodnik →</span></a><a class=\"tile\" href=\"/docs/settings\"><h2>Ustawienia i integracje</h2><p>Połącz funkcje z kanałami i rolami swojego serwera.</p><span>Czytaj przewodnik →</span></a></div></section>" : "");
    public static string? InviteUrl(ulong? botId) => botId is { } id && id != 0 ?
        "https://discord.com/oauth2/authorize?client_id=" + id.ToString(CultureInfo.InvariantCulture) + "&scope=bot%20applications.commands&permissions=0&integration_type=0" : null;
    private static string Home() => """
        <section class="landing-hero">
          <div class="hero-copy"><h1>OazaBot</h1>
          <p>OazaBot to bezpłatny bot dla społeczności czytelniczych na Discordzie. Prowadź biblioteczkę, odkrywaj książki i dyskusje, organizuj wspólne lektury i spotkania — bez opuszczania serwera.</p>
          <div class="actions"><a class="cta" href="/invite">Dodaj do Discorda</a><a class="cta secondary" href="/docs/start">Zacznij korzystać</a></div>
          <p class="fineprint">Nowe serwery aktywuje operator. Nie potrzebujesz osobnego konta ani hasła.</p></div>
          <div class="hero-art"><img src="/assets/oazabot.webp" width="256" height="256" alt="Czytający robot pod palmą"></div>
        </section>
        <section aria-labelledby="features-title"><h2 id="features-title">Co możesz robić z OazaBotem?</h2>
        """ + FeatureCatalog(false) + """
        <div class="actions"><a class="cta secondary" href="/docs/modules">Poznaj wszystkie funkcje</a></div></section>
        <section class="split-panel"><div><h2>Masz własny serwer?</h2><p>Wybierz funkcje dla swojej społeczności, ustal dostęp według ról i połącz bota z istniejącymi kanałami. Możesz korzystać wyłącznie z automatycznych wątków albo z całego zestawu narzędzi.</p><div class="actions"><a class="cta" href="/docs/installation">Instrukcja instalacji</a><a class="cta secondary" href="/docs/administrator">Dla administratorów</a></div></div><div><h2>Twoje dane, Twoja decyzja</h2><p>Biblioteczka jest prywatna, dopóki sam nie zdecydujesz o udostępnieniu półek. Eksport danych i ustawienia prywatności znajdziesz w komendzie /prywatnosc.</p><a href="/docs/privacy">Zarządzaj swoimi danymi →</a></div></section>
        <section class="support-panel"><h2>Potrzebujesz pomocy?</h2><p>Na Discordzie wpisz <code>/pomoc</code>, jeśli komenda jest dostępna. Zajrzyj do <a href="/docs">centrum pomocy</a> lub <a href="/docs/faq">najczęstszych pytań</a>. Problemy i pytania możesz zgłosić na <a href="mailto:discordoazabot@gmail.com">discordoazabot@gmail.com</a>.</p></section>
        """;
    public static string? Render(string slug, string? query = null)
    {
        string title, content, toc = "";
        if (slug == "home")
        {
            title = "OazaBot — Twój czytelniczy towarzysz na Discordzie";
            content = Home();
        }
        else if (slug == "index")
        {
            title = "Centrum pomocy";
            content = "<div class=\"hero\"><h1>Centrum pomocy OazaBota</h1><p>Dowiedz się, jak korzystać z funkcji bota i skonfigurować go dla swojej społeczności.</p><div class=\"actions\"><a class=\"cta\" href=\"/docs/start\">Pierwsze kroki</a><a class=\"cta secondary\" href=\"/docs/modules\">Wszystkie funkcje</a></div></div>" +
                "<h2>Dla czytelników</h2>" + Tiles(Pick("start", "reader", "privacy", "faq")) +
                "<h2>Dla administratorów Discorda</h2>" + Tiles(Pick("installation", "administrator", "recipes", "automation")) +
                "<h2>Komendy i ustawienia</h2><div class=\"cards\"><a class=\"tile\" href=\"/docs/commands\"><h2>Lista komend</h2><p>Wyszukaj komendę i sprawdź, do czego służy.</p></a><a class=\"tile\" href=\"/docs/settings\"><h2>Ustawienia i integracje</h2><p>Opcje, kanały i role dla administratorów.</p></a></div>" +
                "<details class=\"advanced\"><summary>Dokumentacja techniczna i historia zmian</summary>" + Tiles(Pick("hosting", "operator", "technical", "runbook", "changelog", "acceptance")) + "</details>";
        }
        else if (slug == "search")
        {
            title = "Szukaj";
            content = Search(query ?? "");
        }
        else if (slug == "settings")
        {
            title = "Ustawienia";
            content = Settings();
        }
        else if (slug == "commands")
        {
            title = "Komendy";
            content = Commands();
        }
        else if (slug == "modules")
        {
            title = "Funkcje";
            content = "<h1>Funkcje i automatyzacje</h1><p>Wybierz interesującą Cię kategorię. Dostępność funkcji zależy od konfiguracji Twojego serwera.</p>" + FeatureCatalog(true);
        }
        else
        {
            var guide = Guides.SingleOrDefault(x => x.Slug == slug);
            if (guide is null)
                return null;
            title = guide.Label;
            var sections = Sections(Documents.Value[slug]);
            content = "<h1>" + E(title) + "</h1>" + string.Join("", sections.Select(s => "<section id=\"" + s.Id + "\"><span id=\"section-" + s.LegacyIndex + "\"></span><h2>" + E(s.Heading) + "</h2>" + RenderMarkdown(s.Source) + "</section>"));
            toc = "<aside class=\"toc\"><details open><summary>Na tej stronie</summary>" + string.Join("", sections.Select(s => "<a href=\"#" + s.Id + "\">" + E(s.Heading) + "</a>")) + "</details></aside>";
        }
        bool landing = slug == "home";
        bool technical = slug is ("hosting" or "operator" or "technical" or "runbook" or "acceptance");
        string Nav(string target, string label) => "<a href=\"/docs" + (target == "index" ? "" : "/" + E(target)) + "\"" + (slug == target ? " aria-current=\"page\"" : "") + ">" + E(label) + "</a>";
        var nav = Nav("index", "Centrum pomocy") + Nav("start", "Pierwsze kroki") + Nav("reader", "Pełny przewodnik czytelnika") + Nav("modules", "Funkcje") + Nav("commands", "Lista komend") + Nav("privacy", "Prywatność") + Nav("faq", "Najczęstsze pytania") +
            "<details" + (slug is ("installation" or "administrator" or "recipes" or "automation" or "settings") ? " open" : "") + "><summary>Dla administratorów</summary>" + Nav("installation", "Instalacja bota") + Nav("administrator", "Konfiguracja serwera") + "<a href=\"/docs/administrator#role-i-dostep\">Role i uprawnienia</a>" + Nav("settings", "Ustawienia i integracje") + Nav("recipes", "Gotowe konfiguracje") + "<a href=\"/docs/commands#zaleznosci\">Zależności modułów</a></details>" +
            "<details" + (technical ? " open" : "") + "><summary>Dokumentacja techniczna</summary>" + string.Join("", Pick("hosting", "operator", "technical", "runbook", "acceptance").Select(g => Nav(g.Slug, g.Label))) + "</details>" + Nav("changelog", "Historia zmian") + "<a href=\"mailto:discordoazabot@gmail.com\">Kontakt</a>";
        var top = "<header><a class=\"brand\" href=\"/\"><img src=\"/assets/oazabot.webp\" width=\"44\" height=\"44\" alt=\"\">OazaBot</a><div class=\"top-links\"><a href=\"/docs\">Pomoc i dokumentacja</a><a href=\"/docs/installation\">Instalacja</a></div><form action=\"/docs/search\" method=\"get\" role=\"search\"><label for=\"q\" class=\"sr\">Szukaj w dokumentacji</label><input id=\"q\" name=\"q\" maxlength=\"100\" placeholder=\"Szukaj w dokumentacji…\" value=\"" + E(query is { Length: > 100 } ? query[..100] : query) + "\"><button type=\"submit\">Szukaj</button></form></header>";
        var layout = landing ? "<main id=\"main\" class=\"landing\">" + content + "</main>" : "<div class=\"layout\"><nav aria-label=\"Dokumentacja\">" + nav + "</nav><main id=\"main\">" + toc + content + "</main></div>";
        var footer = "<footer><div class=\"footer-links\"><a href=\"/\">OazaBot</a><a href=\"/docs\">Pomoc</a><a href=\"/docs/faq\">FAQ</a><a href=\"/privacy\">Polityka prywatności</a><a href=\"/terms\">Regulamin</a><a href=\"mailto:discordoazabot@gmail.com\">Kontakt</a></div><p>OazaBot to niezależna aplikacja społeczności czytelniczych. Nie jest oficjalnym produktem Discorda.</p><details class=\"footer-tech\"><summary>Informacje techniczne</summary><a href=\"/admin\">Panel operatora</a> · <a href=\"/health/ready\">Gotowość usługi</a> · <a href=\"/docs/technical\">Dokumentacja techniczna</a>" + (technical ? "<br>" + BuildInfo() : "") + "</details></footer>";
        return "<!doctype html><html lang=\"pl\"><head><meta charset=\"utf-8\"><link rel=\"icon\" type=\"image/webp\" href=\"/assets/oazabot.webp\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><meta name=\"description\" content=\"OazaBot — biblioteczka, klub książki i narzędzia dla społeczności czytelniczych na Discordzie.\"><title>" + E(title) + (landing ? "" : " · OazaBot") + "</title><style>" + Css + "</style></head><body><a class=\"skip\" href=\"#main\">Przejdź do treści</a>" + top + layout + footer + "</body></html>";

    }
    private static readonly Lazy<byte[]> Logo = new(() =>
    {
        using var stream = typeof(DocumentationSite).Assembly.GetManifestResourceStream("OazaBot.Assets.oazabot.webp")
            ?? throw new InvalidOperationException("Missing OazaBot logo resource.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    });
    public static byte[] LogoAsset() => (byte[])Logo.Value.Clone();
    public static void Map(WebApplication app)
    {
        IResult Page(HttpContext c, string slug)
        {
            var html = Render(slug, slug == "search" ? c.Request.Query["q"].ToString() : null);
            if (html is null)
                return Results.NotFound();
            c.Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            c.Response.Headers["Referrer-Policy"] = "no-referrer";
            return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8);
        }
        app.MapGet("/assets/oazabot.webp", (HttpContext c) =>
        {
            c.Response.Headers["Cache-Control"] = "public, max-age=86400";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(Logo.Value, "image/webp");
        });
        app.MapGet("/", (HttpContext c) => Page(c, "home"));
        app.MapGet("/invite", (Discord.WebSocket.DiscordSocketClient client) => Results.Redirect(InviteUrl(client.CurrentUser?.Id) ?? "/docs/installation"));
        app.MapGet("/docs", (HttpContext c) => Page(c, "index"));
        app.MapGet("/privacy", (HttpContext c) => Page(c, "privacy-policy"));
        app.MapGet("/terms", (HttpContext c) => Page(c, "terms"));
        app.MapGet("/docs/{slug}", (HttpContext c, string slug) => slug == "home" ? Results.Redirect("/") : Page(c, slug));
    }
    private const string Css = """
        :root{color-scheme:light dark;--bg:#f4f3ed;--surface:#fffefa;--ink:#172b29;--muted:#52635d;--line:#d5ded6;--accent:#17694f;--gold:#ab7735;--soft:#e7f2e9}
        @media(prefers-color-scheme:dark){:root{--bg:#141d20;--surface:#1d292b;--ink:#edf3e9;--muted:#b4c5bd;--line:#354847;--accent:#91dfbb;--gold:#ebc17d;--soft:#233d36}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.65 system-ui,-apple-system,BlinkMacSystemFont,"Segoe UI",sans-serif}a{color:var(--accent);text-underline-offset:.2em}a:focus-visible,button:focus-visible,input:focus-visible,summary:focus-visible{outline:3px solid var(--gold);outline-offset:3px}
        header{display:flex;align-items:center;justify-content:space-between;gap:1rem;padding:1rem max(1.2rem,calc((100vw - 1200px)/2));background:var(--surface);border-bottom:1px solid var(--line)}.brand{font-size:1.35rem;font-weight:800;white-space:nowrap;text-decoration:none;color:var(--ink)}form{display:flex;gap:.45rem;max-width:100%;margin:0}input,button{font:inherit;border:1px solid var(--line);border-radius:.5rem;padding:.55rem .75rem}input{width:clamp(10rem,30vw,24rem);background:var(--bg);color:var(--ink)}button{background:var(--accent);color:var(--bg);font-weight:700;cursor:pointer}.sr,.skip:not(:focus){position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}.skip:focus{display:block;padding:.5rem}
        .layout{display:grid;grid-template-columns:220px minmax(0,1fr);gap:2.5rem;max-width:1200px;margin:auto;padding:2rem 1.2rem 3rem}nav{align-self:start;border-left:2px solid var(--line);padding-left:1rem;position:sticky;top:1rem}nav a,.toc a{display:block;padding:.45rem 0;text-decoration:none;font-weight:600;line-height:1.35}nav a:hover,.toc a:hover{text-decoration:underline}main{min-width:0;max-width:880px}h1,h2,h3{line-height:1.25;letter-spacing:-.025em}h1{font-size:clamp(2rem,4vw,3rem);margin:.2em 0 .65em}h2{font-size:1.5rem;margin:2.1rem 0 .75rem}h3{font-size:1.13rem}section{scroll-margin-top:1rem}p,li{max-width:80ch}li+li{margin-top:.45rem}ul,ol{padding-left:1.5rem}
        .hero{border-bottom:1px solid var(--line);padding-bottom:1.5rem}.eyebrow{letter-spacing:.13em;font-size:.73rem;font-weight:800;color:var(--gold)}.hero p:not(.eyebrow){font-size:1.13rem;color:var(--muted)}.cards{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:1rem;margin:1.5rem 0}.tile,.result{display:block;background:var(--surface);border:1px solid var(--line);border-radius:.8rem;padding:1.2rem;text-decoration:none;color:var(--ink)}.tile h2{margin:0;font-size:1.3rem}.tile p{color:var(--muted)}.tile span{color:var(--accent);font-weight:700}.tile:hover,.result:hover{border-color:var(--accent)}.note{border-left:3px solid var(--gold);padding:.75rem 1rem;background:var(--surface)}.toc{background:var(--surface);padding:1rem 1.3rem;border:1px solid var(--line);border-radius:.65rem;margin-bottom:1.5rem}.toc summary{font-weight:700;cursor:pointer}.toc a{font-size:.92rem}.results{display:grid;gap:.6rem}.result small,.result strong{display:block}.result small{color:var(--muted)}code,pre{font-family:ui-monospace,Consolas,monospace;font-size:.9em}code{overflow-wrap:anywhere;background:var(--soft);border-radius:.25rem;padding:.1em .2em}pre{overflow:auto;background:var(--surface);border:1px solid var(--line);padding:1rem;border-radius:.5rem}pre code{padding:0;background:none;overflow-wrap:normal}.settings{display:grid;grid-template-columns:minmax(0,2fr) minmax(0,1fr);margin:0;border-top:1px solid var(--line)}.settings dt,.settings dd{margin:0;padding:.65rem .5rem;border-bottom:1px solid var(--line);overflow-wrap:anywhere}.settings dd{color:var(--muted)}
        .table-scroll{overflow:auto}table{border-collapse:collapse;width:100%;margin:1rem 0}th,td{text-align:left;padding:.6rem;border-bottom:1px solid var(--line);vertical-align:top}th{background:var(--soft)}nav details{margin:.5rem 0}nav summary{cursor:pointer;font-weight:700}.build{font-size:.78rem;overflow-wrap:anywhere}nav{max-height:calc(100vh - 2rem);overflow:auto}.dependency{border:1px solid var(--line);border-radius:.7rem;padding:1rem;background:var(--surface)}.dependency span{color:var(--muted)}.dependency ul{display:flex;flex-wrap:wrap;gap:.5rem;list-style:none;padding:0}.dependency li{border:1px solid var(--line);background:var(--soft);border-radius:.5rem;padding:.4rem .7rem;margin:0}
        .preview{max-width:640px;margin:1.5rem 0}.mock{background:#282b31;color:#f1f2f4;border-radius:.8rem;padding:1rem}.mock-head{display:flex;gap:.5rem;align-items:center}.avatar{display:grid;place-items:center;width:2rem;height:2rem;border-radius:50%;background:#405b51}.mock-head small{font-size:.65rem;background:#5865f2;padding:0 .25rem;border-radius:.15rem}.mock-card{margin:.75rem 0 0 2.5rem;border-left:4px solid #d6a34a;padding:.7rem 1rem;background:#202328;border-radius:.35rem}.mock-card h3{margin:0;font-size:1.1rem}.mock-actions{display:flex;flex-wrap:wrap;gap:.4rem}.mock-actions span{padding:.35rem .65rem;background:#454b55;border-radius:.25rem;font-size:.82rem}.preview figcaption{font-size:.82rem;color:var(--muted);padding:.55rem 0}footer{border-top:1px solid var(--line);padding:1.5rem;text-align:center;color:var(--muted);font-size:.9rem}
        .top-links,.footer-links,.actions{display:flex;flex-wrap:wrap;align-items:center;gap:.7rem 1.15rem}.top-links a{font-size:.92rem;font-weight:650;text-decoration:none}.landing{max-width:1200px;margin:auto;padding:2.5rem 1.2rem 3rem}.landing-hero{display:grid;grid-template-columns:minmax(0,1.3fr) minmax(0,1fr);align-items:center;gap:2rem;padding:2.25rem 0 2.5rem;border-bottom:1px solid var(--line)}.landing h1{font-size:clamp(2.4rem,5vw,4.4rem);line-height:1.06;margin:0 0 .45em}.hero-copy>p{font-size:1.15rem;color:var(--muted)}.cta{display:inline-flex;align-items:center;justify-content:center;min-height:44px;background:var(--accent);color:var(--bg);border:1px solid var(--accent);border-radius:.6rem;padding:.7rem 1.05rem;font-weight:750;text-decoration:none;text-align:center}.cta.secondary{background:var(--surface);color:var(--ink);border-color:var(--line)}.cta:hover{opacity:.87}.fineprint,.hero-copy .fineprint{font-size:.9rem;color:var(--muted)}.hero-panel{background:var(--surface);border:1px solid var(--line);border-radius:1rem;padding:1.45rem}.hero-panel h2{margin:.75rem 0 1.1rem}.hero-command{color:var(--accent);font-family:ui-monospace,monospace;font-weight:700}.hero-feature{padding:.75rem 0;border-top:1px solid var(--line)}.hero-feature strong,.hero-feature small{display:block}.hero-feature small{color:var(--muted)}.landing .cards{grid-template-columns:repeat(3,minmax(0,1fr))}.landing .tile p{min-height:3em}.split-panel{display:grid;grid-template-columns:1fr 1fr;gap:1.5rem;margin:2.5rem 0}.split-panel>div,.support-panel,.advanced{background:var(--surface);border:1px solid var(--line);border-radius:.8rem;padding:1.35rem}.split-panel h2,.support-panel h2{margin:0 0 .6rem}.advanced summary,.footer-tech summary{cursor:pointer}.advanced summary{font-weight:700}.advanced .cards{margin-bottom:0}nav a[aria-current=page]{color:var(--ink);background:var(--soft);border-radius:.35rem;padding-left:.5rem}nav details a{padding-left:.6rem}.footer-links{justify-content:center}footer p{margin:.75rem auto}.footer-tech{font-size:.82rem}.footer-tech[open] summary{margin-bottom:.5rem}
        .feature-group{margin:2rem 0}.feature-group>h2{font-size:1.28rem;margin:0 0 .65rem;color:var(--ink)}.feature-group>.cards{margin:.75rem 0 1.2rem}.feature-group+.feature-group{border-top:1px solid var(--line);padding-top:1.5rem}.landing .feature-group>.cards{grid-template-columns:repeat(2,minmax(0,1fr))}@media(max-width:720px){.landing .feature-group>.cards{grid-template-columns:1fr}}
        .brand{display:inline-flex;align-items:center;gap:.45rem}.brand img{display:block;width:44px;height:44px;object-fit:contain;flex:none}.hero-art{display:grid;place-items:center;min-width:0}.hero-art img{width:min(100%,256px);height:auto;object-fit:contain}.landing h1{font-size:clamp(2.5rem,5vw,4rem)}@media(max-width:720px){.hero-art{grid-row:1}.hero-art img{width:160px}.landing-hero{gap:.65rem}}
        @media(max-width:950px){.landing .cards{grid-template-columns:repeat(2,minmax(0,1fr))}.top-links{gap:.65rem}.landing-hero{gap:1rem}}
        @media(max-width:720px){.landing{padding:1.25rem 1rem 2rem}.landing-hero,.split-panel{grid-template-columns:1fr}.landing-hero{padding:.7rem 0 1.5rem}.landing .cards{grid-template-columns:1fr}.landing .tile p{min-height:0}.hero-panel{padding:1rem}.top-links{font-size:.9rem}.actions .cta{flex:1 1 11rem}.footer-links{gap:.55rem .9rem}}
        @media(max-width:720px){header{flex-wrap:wrap;padding:1rem}form{width:100%}input{min-width:0;flex:1;width:auto}.layout{grid-template-columns:1fr;gap:1rem;padding:1rem}nav{position:static;max-height:none;display:flex;gap:.35rem .9rem;flex-wrap:wrap;border-left:none;border-bottom:1px solid var(--line);padding:0 0 .7rem}nav a{font-size:.9rem}.cards{grid-template-columns:1fr}.mock-card{margin-left:0}.settings{grid-template-columns:minmax(0,3fr) minmax(0,2fr)}}
        """;
}
