# Przewodnik czytelnika

Zacznij od `/oaza` na Discordzie. OazaBot to narzędzie Twojej społeczności: biblioteczka, klub, przypomnienia i wspólne czytanie w jednym miejscu. Nie potrzebujesz konta na stronie ani hasła operatora.

Przewodnik zbiorczy. Konkretne zadania: [katalog funkcji](/docs/modules) i [FAQ](/docs/faq).

## Pierwsze kroki

1. Wpisz /oaza i wybierz Biblioteczkę, Klub książki, Przypomnienia albo Społeczność / Odkrywaj Oazę.
2. Przyciski otwierają prywatne panele; w normalnym użyciu inni członkowie ich nie widzą.
3. Wstecz prowadzi do panelu nadrzędnego, Menu główne do /oaza, Zamknij usuwa aktualny panel.
4. Jeżeli funkcji nie ma, może być wyłączona, ograniczona rolą lub wymagać konfiguracji kanału. Buddy Read, Bingo, Wyzwania i losowanie z TBR wymagają również dostępu do Biblioteczki. /pomoc pokazuje dostępne funkcje. Gdy nie masz dostępu do żadnej funkcji czytelniczej, menu Oazy nie jest potrzebne; /prywatnosc i /moje-dane pozostają dostępne.

<!-- preview:home -->

## Twoja biblioteczka

1. Otwórz /biblioteczka → Dodaj z katalogu lub Dodaj ręcznie.
2. Wyszukaj tytuł, autora albo ISBN. Wybierz wynik i wydanie, jeśli katalog je zwróci. Google Books i Open Library nie mają wszystkich wydań; brak wyniku nie blokuje ręcznego dodania.
3. Wybierz status: planowana (TBR), czytana, przeczytana, porzucona. Nieznana liczba stron może pozostać pusta.
4. Przeglądaj książki, wybierz półkę, wyszukaj i otwórz szczegóły. Zmieniaj status, postęp, strony, datę ukończenia, ocenę 1–10 i notatkę. Przy usuwaniu sprawdź, który wpis zatwierdzasz.
5. Ustaw roczny cel czytelniczy; statystyki pokażą zapisany postęp. Uzupełniaj rzeczywiste daty ukończenia, bo korzystają z nich także bingo i wyzwania.

<!-- preview:library -->

### Import i eksport

- Import Goodreads: pobierz oryginalny CSV, wybierz Import Goodreads, wgraj plik do 4 MB i 5000 wierszy. Sprawdź podgląd, następnie potwierdź. Import dodaje nowe wpisy i pomija duplikaty; nie nadpisuje istniejących.
- Oceny Goodreads 1–5 przeliczane są na skalę 2–10; oryginalna ocena jest zachowywana. Nie importujemy recenzji. Brak daty ukończenia pozostaje nieznany.
- Eksport CSV biblioteczki jest prywatny. To format OazaBota, nie plik przeznaczony do ponownego importu Goodreads. Pełny eksport własnych danych znajdziesz w /prywatnosc.

### Co przeczytać następnie?

Losuj z TBR (także /losuj-ksiazke) wybiera książkę z planowanych; możesz ponowić losowanie lub świadomie przenieść wybraną na półkę Czytam. Wymaga dostępu do biblioteczki i losowania.

Pick My Next Read: jeśli funkcja i istniejący kanał są skonfigurowane, wybierz w biblioteczce 2–5 różnych książek z jednej strony TBR. Zatwierdzenie udostępnia wybrane tytuły i autorów w katalogu głosowań uprawnionym członkom kanału na 48 godzin. Nie powstaje automatyczna wiadomość na kanale. Autor nie głosuje; inni mogą zmieniać i wycofywać głos. Po zamknięciu wyniki widzi autor oraz osoby, które głosowały. Autor może zakończyć wcześniej, usunąć głosowanie albo rozpocząć zwycięską lekturę; przy remisie sam wybiera zwycięzcę. Reszta półki pozostaje prywatna.

## Klub książki

1. Otwórz /klub. Sprawdź bieżącą lekturę, termin spotkania i etap rundy.
2. W fazie zbierania propozycji dodaj książkę z katalogu lub ręcznie. Możesz wycofać własną propozycję. Limit i ewentualna przerwa dla poprzedniego zwycięzcy zależą od ustawień klubu.
3. Gdy runda głosowania jest otwarta, wybierz jedną propozycję. Możesz zmienić lub wycofać głos. Wyniki w trakcie mogą być ukryte.
4. Po zamknięciu organizator wybiera lekturę, a jeśli dostępna jest ankieta terminów — możesz wskazać wszystkie pasujące daty i zmienić wybór. Organizator ustala ostateczny termin.
5. Sprawdź archiwum lektur, jeśli jest włączone. Subskrypcja klubowych DM jest dobrowolna.

Bot nie sprawdza obecności na spotkaniach ani nie potwierdza, czy przeczytałeś książkę. Zasady uczestnictwa ustala społeczność.

## Przypomnienia

W /przypomnienia wybierz czas względny lub konkretną datę, wpisz treść i ustaw cykl. Możesz edytować, przełożyć, wstrzymać, wznowić i usunąć swoje przypomnienia. Cykle uwzględniają czas polski. W wiadomości DM zwykłe przypomnienie można oznaczyć jako wykonane lub odłożyć. DM muszą być dozwolone w ustawieniach Discorda; dostarczanie jest realizowane w miarę możliwości, nie stanowi gwarancji budzika.

## Odkrywaj Oazę i dyskusje

Jeśli administrator włączy nowy panel, Społeczność (/spolecznosc) otwiera Odkrywaj Oazę. Znajdziesz aktualną lekturę klubu, odnośniki do istniejących kanałów, własną biblioteczkę, profile, statystyki i narzędzia. Nie są zakładane nowe kanały.

- W szczegółach książki mogą pojawić się powiązane posty. W biblioteczce wybierz Odkrywaj dyskusje do moich lektur, aby przeszukać własne planowane, czytane lub wszystkie książki.
- Z menu kontekstowego wiadomości (Aplikacje / Apps) w powiązanym poście wybierz Zobacz książkę w poście; prywatny panel umożliwia dodanie do TBR bez nadpisywania istniejącego wpisu.
- Autor własnego postu na skonfigurowanym forum może, jeśli opcja jest aktywna, użyć Powiąż post z książką. Podaje tytuł, autora i opcjonalnie ISBN. Opublikuj kartę książki wymaga osobnego potwierdzenia; aktualizuje istniejącą kartę bota.
- Bot sprawdza widoczność postów i nie analizuje ich tekstu. Zarchiwizowane lub niewidoczne posty mogą nie pojawić się w wynikach; dyskusje mogą zawierać spoilery.

<!-- preview:discovery -->

## Wizytówka, katalog i wspólne lektury

Otwórz /profil. Przy rozbudowanych wizytówkach możesz wpisać opis, zainteresowania i do pięciu ulubionych książek. To dobrowolne pola tekstowe, nie automatyczna publikacja biblioteczki.

- Udostępnienie profilu pokazuje wizytówkę uprawnionym członkom; osobno możesz udostępnić półki (tytuły, autorów i statusy, nie prywatne notatki, oceny ani daty).
- Katalog czytelników wymaga dodatkowego dołączenia. Możesz się z niego wypisać.
- Wspólne lektury wymagają zgody obu stron na profil, półki i osobny udział w dopasowywaniu. Pokazują konkretne wspólne tytuły i statusy, nie ocenę podobieństwa ludzi. Przeglądanie jest partiami po dziesięciu uczestników.
- Statystyki i trendy mają osobne zgody. Trendy pokazują popularne książki, autorów i ukończone lektury w zamkniętych miesiącach, przy co najmniej pięciu różnych uczestnikach w wyniku. Nie są rankingiem osób i nie reprezentują całej Oazy.

Wycofanie udostępniania profilu usuwa zgodę na półki i katalog; wycofanie półek wyłącza wspólne lektury. Wyłączenie podstawowych statystyk wyłącza trendy.

## Aktywności czytelnicze

Buddy Read (/buddyread): wybierz istniejącą wspólną lekturę, dołącz i zapisuj postęp. Dołączenie udostępnia postęp w grupie. Tworzenie grupy używa wybranej własnej książki i kanału; nie dołączasz automatycznie do cudzych grup. Jeżeli serwer korzysta z istniejącego forum Buddy Read, w pierwszej kolejności użyj jego postów i powiązań książek.

Bingo (/bingo): wybierz planszę i pole, a następnie własną książkę ukończoną w okresie planszy. Sam oceniasz dopasowanie do kategorii. Jedna książka nie powinna zajmować kilku pól tej samej planszy. Zobacz postęp i linie, pobierz prywatną grafikę SVG (otwórz w przeglądarce; okładki z katalogu tylko gdy dostępne). Administrator może włączyć szablony 3×3/5×5 i motywy.

Wyzwania (/wyzwania): utwórz osobisty lub grupowy cel książek lub stron. Zaawansowany kreator pozwala ustalić własny okres, a osobiste cele także na różnych autorów i dni z ukończoną książką. Nie oznacza to liczby dni, kiedy faktycznie czytałeś. Postęp jest przeliczany z biblioteczki i może zmienić się po edycji danych. Dołączając do grupowego celu, udostępniasz swój wkład w sumie; możesz go wycofać.

## Wydarzenia czytelnicze

W Odkrywaj Oazę lub narzędziach wybierz Wydarzenia czytelnicze, jeśli moduły są włączone.

- Czytanki: sprawdź harmonogram i istniejące kanały. Wybierz Przypomnij mi godzinę wcześniej, jeśli termin na to pozwala. To osobiste DM; odwołanie sesji lub utrata dostępu blokuje oczekujące dostarczenie. Przypomnienie ma stały termin.
- Dziennik czytelniczy: wybierz ukończoną książkę lub osiągnięty osobisty cel. Sprawdź podgląd, a dopiero potem Opublikuj wpis. Wiadomość zawiera wybraną lekturę lub cel i przypisanie do Ciebie, nie oceny ani notatki. Nie można automatycznie wycofać już wysłanej wiadomości przez usunięcie danych bota.
- Kronika Oazy: prywatny widok bieżącego i poprzedniego miesiąca. Pokazuje dostępne zdarzenia, archiwum i dobrowolne statystyki. Zaplanowana sesja nie jest dowodem odbycia spotkania; zakończone wyzwanie nie musi oznaczać osiągnięcia celu.

## Dla piszących

W narzędziach wybierz Dla piszących → Konkursy literackie lub /konkursy. Filtruj nabory, sprawdzaj źródło i termin, ustaw przypomnienie (wymaga dostępu do modułu Przypomnienia). Przed wysłaniem pracy zawsze przeczytaj aktualny regulamin organizatora.

## Prywatność i usuwanie danych

/prywatnosc lub Prywatność w /oaza działa niezależnie od ról modułów. Pobierz własny eksport JSON (/moje-dane) i przechowuj prywatnie. Ustawienia prywatności pozwalają wycofać zgody.

Usuwanie wybranych kategorii lub wszystkich danych wymaga wpisania USUŃ. Jest nieodwracalne i dostępne dopiero po zweryfikowaniu przez operatora niezależnego rejestru usunięć. Jeśli przyciski są nieaktywne, skontaktuj się z administracją. Po usunięciu otwórz nowy panel. Przy usuwaniu biblioteczki usuwane są również jej osobiste kopie bingo, głosowania TBR i zapisy dziennika. Pełne usunięcie obejmuje powiązane dane osobiste, ale wspólna historia klubu może zachować tytuły i zbiorcze liczby bez autora propozycji. Minimalny rejestr usunięć pozostaje dla bezpieczeństwa odtwarzania kopii. Wysłane wcześniej wiadomości Discorda nie znikają automatycznie.

## Gdy coś nie działa

- Brak przycisku: sprawdź /pomoc, dostęp do roli i kanału oraz to, czy opcja jest aktywna.
- Stary panel: otwórz /oaza ponownie. Zmiana konfiguracji lub usunięcie danych może unieważnić wcześniejsze kontrolki.
- Brak DM: sprawdź ustawienia prywatności Discorda. Przypomnienie może być opóźnione.
- Brak okładki: wybierz inne wydanie lub uzupełnij ręcznie.
- Niejednoznaczny błąd publikacji: nie klikaj ponownie bez sprawdzenia kanału; zgłoś administratorowi.

W zgłoszeniu podaj godzinę, komendę, nazwę przycisku, oczekiwany efekt i zanonimizowany zrzut. Nie przesyłaj eksportu prywatnych danych ani tokenów.
