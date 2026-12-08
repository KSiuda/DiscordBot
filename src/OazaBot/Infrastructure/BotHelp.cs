namespace OazaBot.Infrastructure;

public static class BotHelp
{
    private static readonly (Feature Feature, string Slug, string Text)[] Topics = [
        (Feature.Library,"library","📚 **Biblioteczka — /biblioteczka**\nDodaj książkę ręcznie lub z katalogu, wybierz półkę, zapisz postęp, ocenę i cel roczny. Import Goodreads i eksport CSV znajdziesz w menu."),
        (Feature.Reminders,"reminders","🔔 **Przypomnienia — /przypomnienia**\nUstaw termin lub cykl; wiadomość przyjdzie przez DM. Możesz ją odłożyć, wstrzymać lub usunąć."),
        (Feature.BookClub,"club","📖 **Klub — /klub**\nZgłaszaj propozycje, głosuj w otwartej rundzie, sprawdzaj lekturę i spotkanie. Powiadomienia DM są dobrowolne."),
        (Feature.ReaderProfile,"profile","👤 **Profil — /profil**\nDodaj opis i dobrowolnie udostępnij półki. Oceny i notatki pozostają prywatne."),
        (Feature.BuddyRead,"buddyread","🤝 **Buddy Read — /buddyread**\nDołącz do wspólnej lektury i zapisuj procentowy postęp."),
        (Feature.Bingo,"bingo","🎯 **Bingo — /bingo**\nPrzypisuj ukończone książki do pól planszy i wygeneruj własną grafikę."),
        (Feature.Challenges,"challenges","🏆 **Wyzwania — /wyzwania**\nUstal cel książek lub stron i śledź postęp samodzielnie lub grupowo."),
        (Feature.LiteraryContests,"contests","✍ **Konkursy — /konkursy**\nPrzeglądaj otwarte nabory, regulaminy i terminy; przypomnienia wymagają dostępu do modułu przypomnień."),
        (Feature.CommunityStatistics,"statistics","📊 **Statystyki — /statystyki-oazy**\nZbiorcze wyniki osób, które wyraziły zgodę. Minimum pięciu aktywnych czytelników."),
        (Feature.RandomTbr,"tbr","🎲 **Losuj — /losuj-ksiazke**\nWylosuj pozycję z własnej półki planowanych książek.")
    ];
    public static string Build(FeaturePolicy policy, IReadOnlyCollection<ulong> roles, bool admin)
    {
        var sections = new List<string> { "**Zacznij od /oaza.** Panele widzisz tylko Ty. W menu Społeczność znajdziesz dodatkowe moduły. Dostęp zależy od ról ustawionych przez administrację." };
        foreach (var (feature, slug, description) in Topics)
        {
            var decision = FeatureAccessService.Evaluate(policy, feature, roles, admin);
            if (decision.Allowed)
                sections.Add(description + " [Instrukcja](https://oazabot.runasp.net/docs/" + slug + ")");
            else if (admin)
                sections.Add("🔒 " + FeatureAccessService.Label(feature) + " — " + decision.Message);
        }
        sections.Add("**Prywatność i pomoc**\n/prywatnosc — eksport i usuwanie własnych danych. /moje-dane — szybki eksport JSON. Zgody zmienisz w ustawieniach prywatności społeczności. Jeśli DM nie przychodzą, sprawdź ustawienia Discorda. W razie problemu skontaktuj się z administracją.");
        if (admin)
            sections.Add("**Administracja**\n/administracja — wątki, pytanie dnia i klub. /uprawnienia — dostęp według ról oraz historia zmian. Nowe moduły są domyślnie dostępne tylko administracji. [Przewodnik](https://oazabot.runasp.net/docs/administrator)");
        sections.Add("**Instrukcje:** [funkcje](https://oazabot.runasp.net/docs/modules) · [komendy](https://oazabot.runasp.net/docs/commands) · [FAQ](https://oazabot.runasp.net/docs/faq) · [Polityka prywatności](https://oazabot.runasp.net/privacy) · [Regulamin](https://oazabot.runasp.net/terms)");
        return string.Join("\n\n", sections);
    }
}
