namespace OazaBot.Features.BookClub.Interactions;

// Group operations by what the organizer is trying to accomplish, not implementation details.
public static class ClubPanelSections
{
    public static bool IsSection(string route) => route is "clubround" or "clubmeeting" or "clubarchive" or "clubrecovery";
    public static string ForAction(string action) => action switch
    {
        "archiwum-odzyskaj" or "archiwum-zwolnij" or "odzyskaj-ogloszenie" or "zwolnij-ogloszenie" or "odzyskaj-karte" or "zwolnij-karte" or "odzyskaj-wydarzenie" or "zwolnij-wydarzenie" or "odlacz-wydarzenie" => "clubrecovery",
        "terminy-admin" or "ankieta-termin" or "wydarzenie" or "wydarzenie-glosowe" or "ogloszenie-spotkania" or "dyskusja" or "karta-miesiaca" => "clubmeeting",
        "archiwum" or "archiwum-dodaj" or "historia" => "clubarchive",
        _ => "clubround"
    };
    public static bool Allows(string route, string action, bool admin) => IsSection(route) && ForAction(action) == route && (admin || action is "lista" or "historia" or "archiwum");
}
