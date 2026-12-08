using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Web.Documentation;

public sealed class DocumentationSiteTests
{
    [Theory]
    [InlineData("home", "<h1>OazaBot</h1>")]
    [InlineData("index", "Centrum pomocy OazaBota")]
    [InlineData("installation", "Instalacja na Discordzie")]
    [InlineData("reader", "Pick My Next Read")]
    [InlineData("administrator", "Opcjonalne funkcje")]
    [InlineData("technical", "ErasureLedger")]
    [InlineData("acceptance", "akceptacyjne")]
    [InlineData("settings", "Czytanki")]
    [InlineData("commands", "/autothread")]
    [InlineData("modules", "Buddy Read")]
    [InlineData("start", "Pierwsze kroki")]
    [InlineData("hosting", "Operator i hosting")]
    [InlineData("operator", "Panel operatora")]
    [InlineData("privacy", "Prywatność")]
    [InlineData("faq", "FAQ")]
    [InlineData("recipes", "Gotowe konfiguracje")]
    [InlineData("runbook", "Procedury awaryjne")]
    [InlineData("changelog", "Historia zmian")]
    [InlineData("library", "Biblioteczka")]
    [InlineData("reminders", "Przypomnienia")]
    [InlineData("club", "Klub książki")]
    [InlineData("profile", "Profile czytelnicze")]
    [InlineData("buddyread", "Buddy Read")]
    [InlineData("bingo", "Bingo")]
    [InlineData("challenges", "Wyzwania")]
    [InlineData("contests", "Konkursy literackie")]
    [InlineData("statistics", "Statystyki społeczności")]
    [InlineData("tbr", "Wybór następnej lektury")]
    [InlineData("discovery", "Odkrywaj Oazę")]
    [InlineData("events", "Wydarzenia czytelnicze")]
    [InlineData("automation", "Automatyzacje")]
    public void EmbeddedPagesRender(string slug, string expected)
    {
        var html = DocumentationSite.Render(slug);
        Assert.NotNull(html);
        Assert.Contains(expected, System.Net.WebUtility.HtmlDecode(html));
        Assert.Contains("lang=\"pl\"", html);
        Assert.Contains("/docs/search", html);
    }
    [Fact]
    public void SearchAndUntrustedTextAreEscaped()
    {
        var html = DocumentationSite.Render("search", "Pick My Next Read")!;
        Assert.Contains("/docs/reader#", html);
        var hostile = DocumentationSite.Render("search", "<script>alert(1)</script>")!;
        Assert.DoesNotContain("<script>", hostile);
        Assert.Contains("&lt;script&gt;", hostile);
        Assert.Null(DocumentationSite.Render("../../appsettings.json"));
        var markdown = DocumentationSite.RenderMarkdown("<script>x</script>\n\n[link](javascript:alert)\n\n[doc](/docs)");
        Assert.DoesNotContain("<script>", markdown);
        Assert.DoesNotContain("href=\"javascript:", markdown);
        Assert.Contains("href=\"/docs\"", markdown);
    }
    [Fact]
    public void SettingsCoverCurrentDefinitionsAndPreviewsAreLabelled()
    {
        var html = DocumentationSite.Render("settings")!;
        foreach (var x in ClubOptions.Definitions)
            Assert.Contains(System.Net.WebUtility.HtmlEncode(x.Label), html);
        foreach (var x in ServerIntegrationRules.Definitions)
            Assert.Contains(System.Net.WebUtility.HtmlEncode(x.Label), html);
        Assert.Contains("nie jest zrzutem ekranu", DocumentationSite.Render("reader"));
    }
    [Fact]
    public void SearchNormalizesPolishAndSupportsSimpleTypos()
    {
        Assert.Contains("/docs/library", DocumentationSite.Render("search", "biblioteczkaa"));
        Assert.Contains("/docs/automation", DocumentationSite.Render("search", "watki"));
        Assert.Contains("/docs/hosting", DocumentationSite.Render("search", "https"));
    }
    [Fact]
    public void TablesLinksAndBuildIdentityAreRendered()
    {
        var html = DocumentationSite.RenderMarkdown("| A | B |\n| --- | --- |\n| x | y |\n\n[help](https://help.monsterasp.net/domains-https/https/lets-encrypt)\n\n[bad](https://example.com)");
        Assert.Contains("<table>", html);
        Assert.Contains("<th scope=\"col\">A</th>", html);
        Assert.Contains("href=\"https://help.monsterasp.net/", html);
        Assert.DoesNotContain("href=\"https://example.com", html);
        var page = DocumentationSite.Render("library")!;
        Assert.DoesNotContain("Kompilacja (nie wydanie)", page);
        Assert.Contains("Kompilacja (nie wydanie)", DocumentationSite.Render("technical"));
        Assert.Contains("id=\"wymagania\"", page);
    }
    [Fact]
    public void PublishedInternalDocLinksResolve()
    {
        var queue = new Queue<string>(new[] { "index", "reader", "administrator", "technical", "acceptance" });
        var seen = new HashSet<string>();
        while (queue.TryDequeue(out var slug))
        {
            if (!seen.Add(slug))
                continue;
            var html = DocumentationSite.Render(slug);
            Assert.NotNull(html);
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(html, "href=\"/docs/([a-z0-9-]+)(?:#[^\"]+)?\""))
            {
                var target = match.Groups[1].Value;
                if (target != "search")
                    queue.Enqueue(target);
            }
        }
        Assert.Contains("buddyread", seen);
        Assert.Contains("hosting", seen);
        Assert.Contains("commands", seen);
    }
    [Fact]
    public void HelpLinksResolveAndRespectAccess()
    {
        var policy = new FeaturePolicy();
        var admin = BotHelp.Build(policy, Array.Empty<ulong>(), true);
        Assert.True(admin.Length <= 4096);
        Assert.Contains("/docs/library", admin);
        Assert.Contains("/docs/buddyread", admin);
        var normal = BotHelp.Build(policy, Array.Empty<ulong>(), false);
        Assert.DoesNotContain("/docs/buddyread", normal);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(admin, @"https://oazabot\.runasp\.net/docs/([a-z0-9-]+)"))
            Assert.NotNull(DocumentationSite.Render(match.Groups[1].Value));
    }
    [Theory]
    [InlineData("privacy-policy", "Polityka prywatności", "/moje-dane")]
    [InlineData("terms", "Regulamin", "wersji beta")]
    public void LegalDocumentsRenderAndAreLinked(string slug, string title, string body)
    {
        var html = DocumentationSite.Render(slug);
        Assert.NotNull(html);
        Assert.Contains(title, html);
        Assert.Contains(body, html);
        Assert.Contains("Konrad Siuda", html);
        Assert.Contains("discordoazabot@gmail.com", html);
        Assert.DoesNotContain("DO UZUPEŁNIENIA", html);
        Assert.DoesNotContain("DO POTWIERDZENIA", html);
        Assert.DoesNotContain("Projekt do zatwierdzenia", html);
        Assert.Contains("href=\"/privacy\"", html);
        Assert.Contains("href=\"/terms\"", html);
        var index = DocumentationSite.Render("index");
        Assert.Contains("href=\"/privacy\"", index);
        Assert.Contains("href=\"/terms\"", index);
    }
    [Fact]
    public void PrivacyLinksToReviewedProviderPolicies()
    {
        var html = DocumentationSite.Render("privacy-policy");
        Assert.Contains("href=\"https://www.monsterasp.net/pages/dpa\"", html);
        Assert.Contains("href=\"https://discord.com/privacy\"", html);
        Assert.Contains("href=\"https://policies.google.com/privacy/frameworks\"", html);
        var hostile = DocumentationSite.RenderMarkdown("[fake](https://discord.com.evil.example/privacy) [credentials](https://discord.com@evil.example/privacy)");
        Assert.DoesNotContain("href=", hostile);
    }
    [Theory]
    [InlineData("home")]
    [InlineData("index")]
    public void PublicEntryPagesAreUserFacing(string slug)
    {
        var html = DocumentationSite.Render(slug)!;
        Assert.DoesNotContain("DROGA DO 1.0", html);
        Assert.DoesNotContain("Zakres wersji 1.0 zaimplementowany", html);
        Assert.DoesNotContain("Kompilacja (nie wydanie)", html);
        Assert.Contains("href=\"/privacy\"", html);
        Assert.Contains("href=\"/terms\"", html);
        Assert.Contains("mailto:discordoazabot@gmail.com", html);
        Assert.Contains("href=\"/docs/start\"", html);
    }
    [Fact]
    public void HomePromotesRealOnboardingAndPublicInviteUsesLeastPrivilege()
    {
        var home = DocumentationSite.Render("home")!;
        Assert.Contains("href=\"/invite\"", home);
        Assert.Contains("href=\"/docs/installation\"", home);
        Assert.Contains("Nowe serwery aktywuje operator", home);
        Assert.Contains("href=\"/docs/library\"", home);
        Assert.Equal("https://discord.com/oauth2/authorize?client_id=123&scope=bot%20applications.commands&permissions=0&integration_type=0", DocumentationSite.InviteUrl(123));
        Assert.Null(DocumentationSite.InviteUrl(null));
        Assert.Null(DocumentationSite.InviteUrl(0));
    }
    [Fact]
    public void NavigationPrioritizesReaderGuideAndDoesNotDuplicateBookClub()
    {
        var html = DocumentationSite.Render("modules")!;
        var start = html.IndexOf("<nav aria-label=", StringComparison.Ordinal);
        var end = html.IndexOf("</nav>", start, StringComparison.Ordinal);
        var nav = html[start..end];
        Assert.DoesNotContain("href=\"/docs/club\"", nav);
        Assert.True(nav.IndexOf("href=\"/docs/start\"", StringComparison.Ordinal) < nav.IndexOf("href=\"/docs/reader\"", StringComparison.Ordinal));
        Assert.True(nav.IndexOf("href=\"/docs/reader\"", StringComparison.Ordinal) < nav.IndexOf("href=\"/docs/modules\"", StringComparison.Ordinal));
        Assert.Contains("Pełny przewodnik czytelnika", nav);
        Assert.Contains("Lista komend", nav);
        Assert.Contains("Dokumentacja techniczna", nav);
        Assert.Contains("mailto:discordoazabot@gmail.com", nav);
        Assert.Contains("id=\"role-i-dostep\"", DocumentationSite.Render("administrator"));
        Assert.Contains("id=\"zaleznosci\"", DocumentationSite.Render("commands"));
    }
    [Fact]
    public void CatalogGroupsAllThirteenModuleGuidesWithoutDuplicatingThem()
    {
        var html = DocumentationSite.Render("modules")!;
        var main = html[html.IndexOf("<main id=\"main\">", StringComparison.Ordinal)..html.IndexOf("</main>", StringComparison.Ordinal)];
        foreach (var heading in new[] { "Moje czytanie", "Czytanie w społeczności", "Wyzwania i wydarzenia", "Zarządzanie społecznością" })
            Assert.Contains(heading, main);
        foreach (var slug in new[] { "library", "reminders", "tbr", "profile", "club", "buddyread", "discovery", "statistics", "bingo", "challenges", "contests", "events", "automation" })
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(main, "href=\"/docs/" + slug + "\"").Cast<System.Text.RegularExpressions.Match>());
    }
    [Fact]
    public void BrandAssetIsEmbeddedAndUsedInPublicPages()
    {
        var bytes = DocumentationSite.LogoAsset();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        Assert.Equal(3954, bytes.Length);
        var home = DocumentationSite.Render("home")!;
        Assert.Contains("<h1>OazaBot</h1>", home);
        Assert.DoesNotContain("Czytaj po swojemu.", home);
        Assert.Contains("class=\"hero-art\"><img src=\"/assets/oazabot.webp\"", home);
        foreach (var slug in new[] { "home", "index", "reader", "privacy-policy", "terms" })
        {
            var page = DocumentationSite.Render(slug)!;
            Assert.Contains("rel=\"icon\" type=\"image/webp\" href=\"/assets/oazabot.webp\"", page);
            Assert.Contains("class=\"brand\" href=\"/\"><img src=\"/assets/oazabot.webp\"", page);
        }
    }
}
