using OazaBot.Infrastructure;
using Xunit;

public sealed class DocumentationSiteTests
{
    [Theory]
    [InlineData("index","OazaBot, krok po kroku.")]
    [InlineData("reader","Pick My Next Read")]
    [InlineData("administrator","Opcjonalne funkcje")]
    [InlineData("technical","ErasureLedger")]
    [InlineData("acceptance","akceptacyjne")]
    [InlineData("settings","Czytanki")]
    public void EmbeddedPagesRender(string slug,string expected)
    {
        var html=DocumentationSite.Render(slug);
        Assert.NotNull(html);Assert.Contains(expected,html);Assert.Contains("lang=\"pl\"",html);
        Assert.Contains("/docs/search",html);
    }
    [Fact]
    public void SearchAndUntrustedTextAreEscaped()
    {
        var html=DocumentationSite.Render("search","Pick My Next Read")!;
        Assert.Contains("/docs/reader#",html);
        var hostile=DocumentationSite.Render("search","<script>alert(1)</script>")!;
        Assert.DoesNotContain("<script>",hostile);Assert.Contains("&lt;script&gt;",hostile);
        Assert.Null(DocumentationSite.Render("../../appsettings.json"));
        var markdown=DocumentationSite.RenderMarkdown("<script>x</script>\n\n[link](javascript:alert)\n\n[doc](/docs)");
        Assert.DoesNotContain("<script>",markdown);Assert.DoesNotContain("href=\"javascript:",markdown);Assert.Contains("href=\"/docs\"",markdown);
    }
    [Fact]
    public void SettingsCoverCurrentDefinitionsAndPreviewsAreLabelled()
    {
        var html=DocumentationSite.Render("settings")!;
        foreach(var x in ClubOptions.Definitions)Assert.Contains(System.Net.WebUtility.HtmlEncode(x.Label),html);
        foreach(var x in ServerIntegrationRules.Definitions)Assert.Contains(System.Net.WebUtility.HtmlEncode(x.Label),html);
        Assert.Contains("nie jest zrzutem ekranu",DocumentationSite.Render("reader"));
    }
}
