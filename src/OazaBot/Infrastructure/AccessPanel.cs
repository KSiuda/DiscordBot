using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
namespace OazaBot.Infrastructure;

// Only ManageGuild may configure policy. IDs, never role names, are authoritative.
public sealed class AccessPanel(BotSettings settings, CommunityStore store, ILogger<AccessPanel> logger)
{
    public static SlashCommandBuilder Command() => new SlashCommandBuilder().WithName("uprawnienia").WithDescription("Zarządzaj rolami i dostępem do funkcji").WithDefaultMemberPermissions(GuildPermission.ManageGuild);
    private SocketGuildUser Admin(SocketInteraction i) => i.GuildId == settings.GuildId && i.User is SocketGuildUser u && u.GuildPermissions.ManageGuild ? u : throw new ArgumentException("Brak uprawnień.");
    private static string Id(SocketGuildUser u, string key) => $"access:{u.Id}:{key}";
    private static string[] Parse(SocketGuildUser u, string id)
    {
        var p = id.Split(':');
        if (p.Length != 3 || p[0] != "access" || p[1] != u.Id.ToString())
            throw new ArgumentException("To nie Twój panel.");
        return p[2].Split('.');
    }
    private static ulong Role(SocketGuildUser u, string? raw)
    {
        if (!ulong.TryParse(raw, out var id) || id == u.Guild.Id || u.Guild.GetRole(id) is null)
            throw new ArgumentException("Wybierz istniejącą rolę inną niż @everyone.");
        return id;
    }
    private static Feature ParseFeature(string raw) => Enum.TryParse<Feature>(raw, out var f) && Enum.IsDefined(f) ? f : throw new ArgumentException("Nieznana funkcja.");
    private static string RoleName(SocketGuildUser u, ulong id) => u.Guild.GetRole(id)?.Name ?? $"usunięta rola ({id})";
    private static string ModeLabel(AccessMode mode) => mode switch { AccessMode.Administration => "tylko administracja", AccessMode.Everyone => "wszyscy", AccessMode.Disabled => "wyłączone dla wszystkich", AccessMode.Roles => "wybrane role", _ => "niedostępne" };
    private static string Describe(SocketGuildUser u, RoleAccessRule rule, bool all = false)
    {
        if (rule.Mode != AccessMode.Roles)
            return ModeLabel(rule.Mode);
        var names = rule.RoleIds.Take(all ? 25 : 3).Select(id => BookIdentity.Clip(RoleName(u, id), all ? 80 : 35));
        return string.Join(", ", names) + (rule.RoleIds.Length > 3 && !all ? $" + {rule.RoleIds.Length - 3} innych" : "") + " + administracja";
    }
    private async Task Render(SocketInteraction i, string title, string body, ComponentBuilder b)
    {
        var e = new EmbedBuilder().WithTitle(title).WithDescription(BookIdentity.Clip(body, 4000)).WithColor(new Color(0xD6A34A)).Build();
        var components = PanelRows.Build(b);
        if (i.HasResponded)
            await i.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = e; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
        else if (i is SocketMessageComponent c)
            await c.UpdateAsync(m => { m.Content = ""; m.Embed = e; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
        else
            await i.RespondAsync(embed: e, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }
    private ComponentBuilder Navigation(ComponentBuilder b, SocketGuildUser u, bool back)
    {
        if (back)
            b.WithButton("Wstecz", Id(u, "home"), ButtonStyle.Secondary, row: 4);
        b.WithButton("Administracja", $"panel:{u.Id}:nav:admin", ButtonStyle.Secondary, row: 4);
        if (FeatureDependencies.Home(store.ReadAccess(), store.ReadIntegrations(), u))
            b.WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4);
        return b.WithButton("Zamknij", $"panel:{u.Id}:close:x", ButtonStyle.Secondary, row: 4);
    }
    private Task Show(SocketInteraction i, SocketGuildUser u, string? notice = null)
    {
        var p = store.ReadAccess();
        var body = "**Dostęp do funkcji**\n" + string.Join("\n", Enum.GetValues<Feature>().Select(f => FeatureAccessService.Label(f) + ": " + Describe(u, p.Rule(f)) + (FeatureDependencies.Parents(f).Length == 0 ? "" : " → " + FeatureDependencies.Describe(p, f)))) + (notice is null ? "" : "\n\n" + notice);
        var menu = new SelectMenuBuilder().WithCustomId(Id(u, "feature")).WithPlaceholder("Wybierz funkcję");
        foreach (var f in Enum.GetValues<Feature>())
            menu.AddOption(FeatureAccessService.Label(f), f.ToString());
        var b = Navigation(PanelRows.Create().WithSelectMenu(menu, row: 0).WithButton("Historia zmian", Id(u, "audit"), row: 1), u, false);
        return Render(i, "🔐 Role i uprawnienia", body, b);
    }
    private Task FeatureMenu(SocketInteraction i, SocketGuildUser u, Feature f, string? notice = null)
    {
        var policy = store.ReadAccess();
        var rule = policy.Rule(f);
        var parents = FeatureDependencies.Parents(f);
        var body = "**Skonfigurowany dostęp:** " + Describe(u, rule, true) + "\n**Efektywny dostęp:** " + FeatureDependencies.Describe(policy, f) + (parents.Length == 0 ? "" : "\n**Wymaga:** " + string.Join(", ", parents.Select(x => FeatureAccessService.Label(x) + " (" + Describe(u, policy.Rule(x)) + ")"))) + "\n\nWybierz sposób dostępu. Przy wybranych rolach wystarczy dowolna jedna z nich. Administracja ma dostęp, chyba że funkcja jest wyłączona dla wszystkich." + (f == Feature.BookClub ? "\nKlub pozostaje dostępny tylko dla administracji i przypisanych ról." : "") + (notice is null ? "" : "\n\n" + notice);
        var b = PanelRows.Create().WithButton("Tylko administracja", Id(u, "mode." + f + ".Administration"), disabled: rule.Mode == AccessMode.Administration, row: 0)
            .WithButton("Wybrane role", Id(u, "roles." + f), row: 0);
        if (f != Feature.BookClub)
            b.WithButton("Wszyscy", Id(u, "mode." + f + ".Everyone"), disabled: rule.Mode == AccessMode.Everyone, row: 0);
        b.WithButton("Wyłącz dla wszystkich", Id(u, "mode." + f + ".Disabled"), ButtonStyle.Danger, disabled: rule.Mode == AccessMode.Disabled, row: 1)
            ;
        return Render(i, "🔐 " + FeatureAccessService.Label(f), body, Navigation(b, u, true));
    }
    public async Task OpenAsync(SocketSlashCommand c)
    {
        try
        {
            var u = Admin(c);
            await Show(c, u);
        }
        catch (Exception e) { await Error(c, e); }
    }
    public async Task HandleAsync(SocketMessageComponent c)
    {
        try
        {
            var u = Admin(c);
            var a = Parse(u, c.Data.CustomId);
            if (a.Length == 1 && a[0] == "home")
            {
                await Show(c, u);
                return;
            }
            if (a.Length == 1 && a[0] == "audit")
            {
                var entries = store.RecentAccessAudit();
                var body = entries.Length == 0 ? "Brak zapisanych zmian." : string.Join("\n", entries.Select(e => $"<t:{e.At.ToUnixTimeSeconds()}:f> • <@{e.Actor}> • {e.Target}: {e.Before} → {e.After}"));
                await Render(c, "Historia administracyjna", body, Navigation(PanelRows.Create(), u, true));
                return;
            }
            if (a.Length == 1 && a[0] == "feature")
            {
                await FeatureMenu(c, u, ParseFeature(c.Data.Values.Single()));
                return;
            }
            if (a.Length == 3 && a[0] == "mode")
            {
                var f = ParseFeature(a[1]);
                if (!Enum.TryParse<AccessMode>(a[2], out var mode) || mode is not (AccessMode.Administration or AccessMode.Everyone or AccessMode.Disabled) || f == Feature.BookClub && mode == AccessMode.Everyone)
                    throw new ArgumentException("Nieprawidłowy tryb.");
                await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                await store.ChangeAccessAsync(u.Id, p => p.Set(f, mode));
                await FeatureMenu(c, u, f, "Zapisano.");
                return;
            }
            if (a.Length == 2 && a[0] == "roles")
            {
                var f = ParseFeature(a[1]);
                var m = new ModalBuilder().WithCustomId(Id(u, "setroles." + f)).WithTitle("Role — " + FeatureAccessService.Label(f))
                    .AddSelectMenu("Role uprawniające do dostępu", "roles", type: ComponentType.RoleSelect, minValues: 1, maxValues: 25);
                await c.RespondWithModalAsync(m.Build());
                return;
            }
            throw new ArgumentException("Nieaktualny panel. Otwórz /uprawnienia ponownie.");
        }
        catch (Exception e) { await Error(c, e); }
    }
    public async Task HandleModalAsync(SocketModal m)
    {
        try
        {
            var u = Admin(m);
            var a = Parse(u, m.Data.CustomId);
            if (a.Length != 2 || a[0] != "setroles")
                throw new ArgumentException("Nieaktualny formularz. Otwórz /uprawnienia ponownie.");
            var f = ParseFeature(a[1]);
            var field = m.Data.Components.FirstOrDefault(c => c.CustomId == "roles");
            var ids = (field?.Values ?? Array.Empty<string>()).Select(raw => Role(u, raw)).Distinct().ToArray();
            if (ids.Length is < 1 or > 25)
                throw new ArgumentException("Wybierz od 1 do 25 ról.");
            await InteractionTelemetry.ObserveAsync(m, m.DeferAsync(ephemeral: true));
            await store.ChangeAccessAsync(u.Id, p => p.Set(f, AccessMode.Roles, ids));
            await FeatureMenu(m, u, f, "Zapisano. Zmiany obowiązują od razu. Lista komend odświeży się automatycznie.");
        }
        catch (Exception e) { await Error(m, e); }
    }
    private async Task Error(SocketInteraction i, Exception e)
    {
        logger.LogWarning(e, "Access configuration failed");
        var msg = e is ArgumentException ? e.Message : "Nie udało się zmienić uprawnień.";
        if (i.HasResponded)
            await i.FollowupAsync(msg, ephemeral: true, allowedMentions: AllowedMentions.None);
        else
            await i.RespondAsync(msg, ephemeral: true, allowedMentions: AllowedMentions.None);
    }
}
