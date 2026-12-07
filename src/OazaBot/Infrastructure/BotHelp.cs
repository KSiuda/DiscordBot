namespace OazaBot.Infrastructure;

public static class BotHelp
{
    private static readonly (Feature Feature,string Text)[] Topics=[
        (Feature.Library,"📚 **Biblioteczka — /biblioteczka**\nDodaj książkę ręcznie lub z katalogu, wybierz półkę, zapisz postęp, ocenę i cel roczny. Import Goodreads i eksport CSV znajdziesz w menu."),
        (Feature.Reminders,"🔔 **Przypomnienia — /przypomnienia**\nUstaw termin lub cykl; wiadomość przyjdzie przez DM. Możesz ją odłożyć, wstrzymać lub usunąć."),
        (Feature.BookClub,"📖 **Klub — /klub**\nZgłaszaj propozycje, głosuj w otwartej rundzie, sprawdzaj lekturę i spotkanie. Powiadomienia DM są dobrowolne."),
        (Feature.ReaderProfile,"👤 **Profil — /profil**\nDodaj opis i dobrowolnie udostępnij półki. Oceny i notatki pozostają prywatne."),
        (Feature.BuddyRead,"🤝 **Buddy Read — /buddyread**\nDołącz do wspólnej lektury i zapisuj procentowy postęp."),
        (Feature.Bingo,"🎯 **Bingo — /bingo**\nPrzypisuj ukończone książki do pól planszy i wygeneruj własną grafikę."),
        (Feature.Challenges,"🏆 **Wyzwania — /wyzwania**\nUstal cel książek lub stron i śledź postęp samodzielnie lub grupowo."),
        (Feature.LiteraryContests,"✍ **Konkursy — /konkursy**\nPrzeglądaj otwarte nabory, regulaminy i terminy; przypomnienia wymagają dostępu do modułu przypomnień."),
        (Feature.CommunityStatistics,"📊 **Statystyki — /statystyki-oazy**\nZbiorcze wyniki osób, które wyraziły zgodę. Minimum pięciu aktywnych czytelników."),
        (Feature.RandomTbr,"🎲 **Losuj — /losuj-ksiazke**\nWylosuj pozycję z własnej półki planowanych książek.")
    ];
    public static string Build(FeaturePolicy policy,IReadOnlyCollection<ulong> roles,bool admin)
    {
        var sections=new List<string>{"**Zacznij od /oaza.** Panele widzisz tylko Ty. W menu Społeczność znajdziesz dodatkowe moduły. Dostęp zależy od ról ustawionych przez administrację."};
        foreach(var (feature,description) in Topics){
            var decision=FeatureAccessService.Evaluate(policy,feature,roles,admin);
            if(decision.Allowed)sections.Add(description);
            else if(admin)sections.Add("🔒 "+FeatureAccessService.Label(feature)+" — "+decision.Message);
        }
        sections.Add("**Prywatność i pomoc**\n/prywatnosc — eksport i usuwanie własnych danych. /moje-dane — szybki eksport JSON. Zgody zmienisz w ustawieniach prywatności społeczności. Jeśli DM nie przychodzą, sprawdź ustawienia Discorda. W razie problemu skontaktuj się z administracją.");
        if(admin)sections.Add("**Administracja**\n/administracja — wątki, pytanie dnia i klub. /uprawnienia — dostęp według ról oraz historia zmian. Nowe moduły są domyślnie dostępne tylko administracji.");
        sections.Add("**Instrukcje:** [funkcje](https://oazabot.runasp.net/docs/modules) · [komendy](https://oazabot.runasp.net/docs/commands) · [FAQ](https://oazabot.runasp.net/docs/faq)");
        return string.Join("\n\n",sections);
    }
}
