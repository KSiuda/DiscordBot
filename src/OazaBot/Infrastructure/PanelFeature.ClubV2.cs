using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.BookClub;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    private async Task CandidateCard(SocketMessageComponent c, SocketGuildUser u, string round, int page, string? result = null)
    {
        var d = store.Read(x => x);
        if (!d.Integrations.Club.CandidateCards)
            throw new ArgumentException("Karty kandydatów są wyłączone. Wróć do /klub.");
        var b = Back(u, "club");
        if (d.RoundId != round || d.Proposals.Count == 0)
        {
            await Update(c, "📚 Propozycje klubowe", "Brak propozycji w tej rundzie. Wróć do aktualnego panelu.", b);
            return;
        }
        var entries = d.Proposals.OrderBy(x => x.Id).ToArray();
        page = Math.Clamp(page, 0, entries.Length - 1);
        var p = entries[page];
        var open = d.VotingOpen && (d.VotingDeadline is null || d.VotingDeadline > DateTimeOffset.UtcNow);
        bool showCounts = !d.VotingOpen || !d.HideLiveResults || Admin(u);
        var embed = new EmbedBuilder().WithTitle(Clip(p.Title, 256)).WithDescription(Clip(p.Author, 120))
            .WithColor(new Color(0xD6A34A)).WithAuthor("📚 Propozycje klubowe")
            .WithFooter($"{page + 1}/{entries.Length} • {ClubLifecycle.Label(ClubLifecycle.Phase(d))}");
        if (CatalogJson.SafeCover(p.CoverUrl) is { } cover)
            embed.WithThumbnailUrl(cover);
        if (showCounts && ClubLifecycle.Phase(d) != ClubPhase.Collecting)
            embed.AddField("Głosy", d.Votes.Values.Count(v => v == p.Id), true);
        if (d.Votes.TryGetValue(u.Id, out var own) && own == p.Id)
            embed.AddField("Twój głos", "✓ Wybrano tę książkę");
        if (open)
            b.WithButton(own == p.Id ? "Twój wybór" : "Głosuję na tę książkę", Uid(u, $"candidatevote.{round}.{p.Id}.{page}"), ButtonStyle.Success, row: 0, disabled: own == p.Id);
        b.WithButton("◀ Poprzednia", Uid(u, $"candidate.{round}.{Math.Max(0, page - 1)}"), disabled: page == 0, row: 1)
            .WithButton("Następna ▶", Uid(u, $"candidate.{round}.{Math.Min(entries.Length - 1, page + 1)}"), disabled: page == entries.Length - 1, row: 1);
        if (result is not null)
            embed.AddField("Informacja", Clip(result, 200));
        var e = embed.Build();
        var buttons = PanelRows.Build(b);
        if (c.HasResponded)
            await Finish(c, e, buttons);
        else
            await c.UpdateAsync(m => { m.Content = ""; m.Embed = e; m.Components = buttons; m.AllowedMentions = AllowedMentions.None; });
    }
    private async Task MeetingPollView(SocketMessageComponent c, SocketGuildUser u, bool manage = false, string? result = null)
    {
        if (manage && !ClubAdmin(u))
            throw new ArgumentException("Brak uprawnień.");
        var d = store.Read(x => x);
        if (!d.Integrations.Club.MeetingPoll)
            throw new ArgumentException("Ankiety terminów są wyłączone.");
        var p = ClubMeetingPollRules.Current(d);
        var b = Back(u, manage ? "clubadmin" : "club");
        if (p is null)
        {
            await Update(c, "🗓️ Terminy spotkania", "Nie ma aktywnej ankiety terminów.", b);
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var counts = p.Counts();
        var own = p.Votes.GetValueOrDefault(u.Id) ?? Array.Empty<int>();
        var desc = $"**{d.CurrentClubBook!.Title}**\n" + (p.Open ? "Zaznacz wszystkie terminy, które Ci odpowiadają. Możesz zmienić wybór." : "Organizator zatwierdził termin.") + "\n\n" +
            string.Join("\n", p.Options.Select((date, i) => $"{(p.Selected == i ? "✅ " : own.Contains(i) ? "✓ " : "")}<t:{date.ToUnixTimeSeconds()}:F> — **{counts[i]}** os." + (p.Open && date <= now ? " (minął)" : "")));
        if (p.Open)
        {
            var future = p.Options.Select((date, i) => (date, i)).Where(x => x.date > now).ToArray();
            if (future.Length > 0)
            {
                var vote = new SelectMenuBuilder().WithCustomId(Uid(u, "meetingvote." + p.Id + "." + (manage ? "1" : "0"))).WithPlaceholder("Wybierz wszystkie pasujące terminy").WithMinValues(1).WithMaxValues(future.Length);
                foreach (var (date, i) in future)
                    vote.AddOption(TimeZoneInfo.ConvertTime(date, Warsaw).ToString("ddd dd.MM.yyyy HH:mm", Polish), i.ToString(CultureInfo.InvariantCulture), isDefault: own.Contains(i));
                b.WithSelectMenu(vote, row: 0);
            }
            if (own.Length > 0)
                b.WithButton("Wycofaj dostępność", Uid(u, "meetingclear." + p.Id + "." + (manage ? "1" : "0")), row: 1);
            if (manage)
            {
                if (future.Length > 0)
                {
                    var choose = new SelectMenuBuilder().WithCustomId(Uid(u, "meetingchoose." + p.Id)).WithPlaceholder("Zatwierdź termin i zakończ ankietę");
                    foreach (var (date, i) in future)
                        choose.AddOption(TimeZoneInfo.ConvertTime(date, Warsaw).ToString("ddd dd.MM.yyyy HH:mm", Polish), i.ToString(CultureInfo.InvariantCulture), $"{counts[i]} głosów");
                    b.WithSelectMenu(choose, row: 2);
                }
                b.WithButton("Anuluj ankietę", Uid(u, "meetingcancel." + p.Id), ButtonStyle.Danger, row: 1);
            }
        }
        if (result is not null)
            desc += "\n\n" + result;
        await Update(c, "🗓️ Terminy spotkania", desc, b);
    }
    private async Task<bool> HandleClubV2Async(SocketMessageComponent c, SocketGuildUser u, string[] a)
    {
        switch (a[0])
        {
            case "candidate":
                if (a.Length != 3)
                    throw new ArgumentException("Otwórz aktualny panel.");
                await CandidateCard(c, u, a[1], int.Parse(a[2]));
                return true;
            case "candidatevote":
                {
                    if (a.Length != 4)
                        throw new ArgumentException("Otwórz aktualny panel.");
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var ok = await store.ChangeAsync(d => d.Integrations.Club.CandidateCards && d.RoundId == a[1] && FeatureAccessService.Evaluate(d.Access, Feature.BookClub, (IGuildUser)u).Allowed && CommunityRules.Vote(d, u.Id, int.Parse(a[2])));
                    await CandidateCard(c, u, a[1], int.Parse(a[3]), ok ? "Zapisano głos." : "Głosowanie niedostępne.");
                    return true;
                }
            case "meetingvote":
            case "meetingclear":
                {
                    if (a.Length != 3 || a[2] is not ("0" or "1") || a[2] == "1" && !ClubAdmin(u))
                        throw new ArgumentException("Brak uprawnień.");
                    var selected = a[0] == "meetingclear" ? Array.Empty<int>() : c.Data.Values.Select(int.Parse).ToArray();
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    await store.ChangeAsync(d =>
                    {
                        FeatureAccessService.Require(d.Access, Feature.BookClub, (IGuildUser)u);
                        ClubMeetingPollRules.Vote(d, a[1], u.Id, selected, DateTimeOffset.UtcNow);
                        return true;
                    });
                    await MeetingPollView(c, u, a[2] == "1", "Zapisano dostępność.");
                    return true;
                }
            case "meetingchoose":
                {
                    if (a.Length != 2 || !ClubAdmin(u))
                        throw new ArgumentException("Brak uprawnień.");
                    var index = int.Parse(c.Data.Values.Single());
                    await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                    var chosen = await store.ChangeAuditedAsync(u.Id, "Termin spotkania", "klub", d =>
                    {
                        if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)u).RoleIds, Admin(u), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                            throw new ArgumentException("Brak uprawnień.");
                        return ClubMeetingPollRules.Select(d, a[1], index, DateTimeOffset.UtcNow);
                    });
                    await MeetingPollView(c, u, true, $"Zatwierdzono <t:{chosen.ToUnixTimeSeconds()}:F>. Wydarzenie Discorda nie zostało jeszcze utworzone.");
                    return true;
                }
            case "meetingcancel":
                if (a.Length != 2 || !ClubAdmin(u))
                    throw new ArgumentException("Brak uprawnień.");
                await Update(c, "Anulować ankietę?", "Wszystkie indywidualne głosy dostępności zostaną usunięte.",
                    Back(u, "clubadmin").WithButton("Tak, anuluj", Uid(u, "meetingcancelok." + a[1]), ButtonStyle.Danger, row: 0));
                return true;
            case "meetingcancelok":
                if (a.Length != 2 || !ClubAdmin(u))
                    throw new ArgumentException("Brak uprawnień.");
                await InteractionTelemetry.ObserveAsync(c, c.DeferAsync());
                await store.ChangeAuditedAsync(u.Id, "Anulowano ankietę", "klub", d =>
                {
                    if (!FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)u).RoleIds, Admin(u), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole)))
                        throw new ArgumentException("Brak uprawnień.");
                    ClubMeetingPollRules.Cancel(d, a[1]);
                    return true;
                });
                await Result(c, u, "clubadmin", "Anulowano ankietę.");
                return true;
            default:
                return false;
        }
    }
}
