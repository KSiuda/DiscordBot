# OazaBot 🌴

Bot społeczności czytelniczej Oazy. .NET 10, Discord.Net, PostgreSQL (lub JSON dla jednego serwera).

**Zacznij tutaj:** [Instrukcja użytkownika](docs/user-guide.md) · [Instrukcja administracji](docs/admin-guide.md) · [Panel operatora](docs/operator-dashboard.md)

> Poniżej historyczny opis techniczny i instrukcje wcześniejszych wersji. Aktualne zasady dostępu i konfiguracji są w dokumentacji powyżej.

# OazaBot v0.2.0

Bot Discorda dla Oazy Czytelników. .NET 10 + Discord.Net. Jeden serwer, jedna instancja, konfiguracja JSON. Nie zapisuje treści wiadomości ani nie wymaga Message Content Intent.

## Discord

1. https://discord.com/developers/applications → New Application.
2. Bot → Reset Token. Zachowaj token lokalnie.
3. Installation → Guild Install → bot, applications.commands. Uprawnienia: View Channels, Send Messages, Create Public Threads, Read Message History. Bez Administrator.
4. Zainstaluj na serwerze testowym i skopiuj ID serwera w trybie deweloperskim.

## Uruchomienie lokalne

```bash
dotnet user-secrets set "Discord:Token" "TWOJ_TOKEN" --project src/OazaBot
dotnet user-secrets set "Discord:GuildId" "ID_SERWERA" --project src/OazaBot
dotnet run --project src/OazaBot
```

Użyj SDK .NET 10 i środowiska Development dla user secrets (np. ustaw ASPNETCORE_ENVIRONMENT=Development). Alternatywnie zmienne środowiskowe Discord__Token i Discord__GuildId. Nigdy nie commituj tokenu.

Komendy dla użytkowników z Manage Server:
- /autothread enable kanal:#test-bota
- /autothread disable kanal:#test-bota
- /autothread list

Bot tworzy publiczne wątki pod nowymi zwykłymi wiadomościami na włączonych kanałach. Pomija boty, webhooki, odpowiedzi i wiadomości wewnątrz wątków. Archiwizacja po dobie nieaktywności.

## MonsterASP

Utwórz witrynę ASP.NET Core .NET 10, ustaw Discord__Token i Discord__GuildId. Storage__Path musi wskazywać na trwały, zapisywalny plik poza wwwroot i katalogiem nadpisywanym podczas wdrożeń. Domyślnie App_Data/autothreads.json. Włącz AlwaysRunning i potwierdź dostęp do wss://gateway.discord.gg oraz HTTPS Discord API.

Publikacja: dotnet publish src/OazaBot/OazaBot.csproj -c Release -o publish. CI publikuje artefakt i wdraża na main po ustawieniu DEPLOY_ENABLED=true lub ręcznym workflow_dispatch.
Health checks: /health/live i /health/ready. Ready nie sprawdza realnego tworzenia wątków.
Kolejka 512 elementów odrzuca nowe zadania po zapełnieniu; wiadomości podczas przerwy mogą zostać pominięte. JSON nie jest magazynem dla wielu instancji.

## Testy

dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj

Test ręczny: włącz kanał, wyślij wiadomość, sprawdź wątek, sprawdź inny kanał i wiadomości w wątku, wyłącz kanał i sprawdź restart. Zweryfikuj uprawnienia zwykłego użytkownika.

## Moduły v0.2 (zakres po przeglądzie)

Starboard i samodzielny wybór ról zostały usunięte. Bot nie potrzebuje Manage Roles ani intentu reakcji. Rejestracja poleceń zastępuje listę komend aplikacji na skonfigurowanym serwerze. Nadal jedna instancja i jeden serwer; dane JSON w Storage__Path i pliku obok z sufiksem .community.json. Wykonaj kopię obu plików. Nie zmieniaj GuildId na istniejącym magazynie, jeśli dane pochodzą z innego serwera.

| Moduł | Komendy |
|---|---|
| Auto Threads | /autothread enable, disable, list, settings (kanal, nazwa, minuty, powitanie); {user}, {channel}; 60/1440/4320/10080 minut |
| Przypomnienia | /przypomnienie dodaj (minuty, tekst, cykl), termin (data, tekst, cykl), grupowe, termin-grupowy, lista, lista-grupowa, anuluj |
| Pytanie dnia | /pytaniednia dodaj, lista, usun, ustaw (kanal, godzina), wylacz |
| Biblioteczka | /biblioteczka dodaj, lista (status, szukaj, strona), status, postep, ocena, szczegoly, usun, cel, statystyki |
| Klub książki | /klub proponuj, lista, glosuj, wycofaj, otworz (nazwa, koniec), karta, wyniki, historia, zamknij, reset, wydarzenie |

Przykłady (wybierz parametry w interfejsie Discorda):
- /przypomnienie termin data:2027-01-15 18:00 tekst:Spotkanie klubu cykl:raz
- /przypomnienie dodaj minuty:60 tekst:Czas na lekturę cykl:codziennie
- /biblioteczka dodaj tytul:Piranesi autor:Susanna Clarke strony:272 status:czytana
- /biblioteczka postep id:42 strony:100
- /biblioteczka ocena id:42 ocena:9 notatka:Świetny klimat
- /biblioteczka status id:42 status:przeczytana data:2026-12-04
- /biblioteczka cel ksiazki:50 rok:2027
- /klub otworz nazwa:Lektura stycznia koniec:2027-01-10 20:00
- /klub karta kanal:#klub-ksiazki (publiczna lista rozwijana, maks. 30 propozycji w dwóch menu)
- /klub wyniki kanal:#klub-ksiazki

Przypomnienia cykliczne powtarzają się co 24h lub 168h (stały interwał, nie stała godzina lokalna podczas zmiany czasu). Daty bez offsetu to czas polski; niejednoznaczne godziny wymagają offsetu. Maks. 20 aktywnych przypomnień na osobę. Bot sprawdza kolejkę co 30 sekund, pomija zaległe powtórzenia i próbuje dostarczyć jedną zaległą wiadomość. Po trzech niepowodzeniach jednorazowe przypomnienie znika; cykliczne przechodzi do następnego terminu. DM wymagają zgody odbiorcy. Brak pingów w wiadomościach grupowych. Dostarczanie best-effort, możliwy duplikat po awarii.

Biblioteczki prywatne; ręczne metadane, statusy planowana/czytana/przeczytana/porzucona, postęp, ocena 1–10, notatka, data ukończenia, filtr i paginacja po 10, roczny cel i statystyki. Dotychczasowe wpisy zachowują status przeczytana. Nie ma pobierania okładek ani zewnętrznego API. Klub: jedna runda, jeden zmienialny głos na osobę; stare karty nie przyjmują głosów w nowej rundzie. Termin automatycznie blokuje głosy i zamyka rundę przy kolejnym tyknięciu harmonogramu. Wyniki publikuje administracja. Historia zachowuje rundy (komenda pokazuje 10); reset nie usuwa archiwum. Wydarzenia zewnętrzne Discorda wymagają Create Events. Powitania wymagają Send Messages in Threads. Nie nadawaj Administrator.

### Testy akceptacyjne

- Auto Threads i Pytanie dnia: sprawdź konfigurację, wiadomości i restart.
- Przypomnienia: test DM i kanału, data, cykl, anulowanie, brak uprawnień użytkownika do grupowych.
- Biblioteczka: dodaj, zmień status i postęp, oceń, wyszukaj, ustaw cel, sprawdź prywatność i restart.
- Klub: zgłoś dwie propozycje, otwórz rundę, opublikuj kartę, zmień głos, sprawdź termin i wyniki, historię, stary formularz po resecie, wydarzenie.
- Zweryfikuj, że /starboard i /role nie są już rejestrowane.
- CI: dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj. Deployment tylko z main zgodnie z ustawieniami CI.

## Interaktywne panele (feature/interactive-ui)

/oaza, /biblioteczka, /przypomnienia, /klub, /administracja, /pomoc otwierają prywatne panele. Skróty biblioteczki przeniesiono do /ksiazki, klubu do /klub-komendy. Pozostałe skróty bez zmian. Formularze korzystają z tej samej logiki co komendy. Kanały w formularzach podaje się jako ID. Wyniki długich list mogą być skrócone w panelu; pełne wyniki dostępne przez skróty. Formularz otwiera nową prywatną odpowiedź; nawigacja przyciskami aktualizuje panel. Auto Threads nadal przez /autothread. Testy na żywo wymagane.

## Katalog i import (0.3, gałąź rozwojowa)

- /szukaj-ksiazki tytul [cel: biblioteczka lub klub] — Google Books (wydania) i Open Library (dzieła), prywatny wybór, karta i zapis.
- /import-goodreads plik — oryginalny Goodreads CSV do 4 MB / 5000 wierszy. Import tylko dodaje; duplikaty pomija. Brak daty pozostaje nieznany, oceny 1–5 są zachowane i przeliczone na 2–10. Nie importuje recenzji.
- /eksport-biblioteczki — prywatny CSV OazaBota, nie jest formatem importu Goodreads.
- Opcjonalny Books__GoogleApiKey. Bez klucza Google może ograniczać zapytania. Open Library zwraca na razie dzieła, nie konkretne wydania; nieznana liczba stron = 0.
- Brak automatycznej synchronizacji, brak scrapingu LubimyCzytać. Wyszukiwarka nie wysyła identyfikatora Discord do katalogów. Testy na żywo wymagane.


## Interfejs 0.3 — testy akceptacyjne UX

Punktem wejścia jest /oaza. Panele są prywatne. Skróty slash pozostają dla zaawansowanych użytkowników.

| Moduł | Sprawdź na testowym serwerze |
| --- | --- |
| Menu główne | Statystyki, najbliższe aktywne przypomnienie, aktualna lektura, administracja tylko dla uprawnionych. Wstecz, menu i zamknięcie. |
| Biblioteczka | Dodaj książkę z katalogu, przełącz półkę, wyszukaj po tytule/autorze, przejdź między stronami, wybierz książkę, zmień postęp, ocenę, status, liczbę stron i datę ukończenia; anuluj oraz zatwierdź usunięcie. |
| Katalog | Wyszukaj polski tytuł, sprawdź wynik Google Books i Open Library, wybierz wydanie, wróć do wyników; dodaj do biblioteczki oraz klubu. Sprawdź brak wyników. |
| Goodreads | W panelu wybierz import, prześlij CSV, sprawdź podgląd, anuluj, ponów i zatwierdź. Powtórz import (duplikaty); pobierz prywatny eksport. |
| Przypomnienia | Szybkie, kalendarz z przewijaniem miesięcy, grupa z kanałem, cykl raz/dzień/tydzień/miesiąc. Edytuj treść, zmień datę, wstrzymaj, wznów, anuluj. Sprawdź DM i jednokrotne odłożenie. |
| Klub | Dodaj propozycje, wycofaj własną, otwórz rundę, ustaw widoczność wyników, zapisz i wycofaj głos, wybierz kanał karty, zamknij, wybierz aktualną lekturę, obejrzyj historię, utwórz spotkanie. Włącz/wyłącz subskrypcję DM; oddaj głos z DM. |
| Pytanie dnia | Dodaj, wybierz, edytuj i usuń pytanie; wybierz kanał i czas, opublikuj teraz, wyłącz harmonogram. |
| Auto Threads | Wybierz kanał, włącz, ustaw nazwę, powitanie i archiwizację, wyślij wiadomość, sprawdź wątek, wyłącz. |
| Prywatność | Zwykły użytkownik nie może uruchomić operacji administracyjnych; nie widzi cudzych książek i przypomnień. DM klubowe są opt-in. |

Uwagi: formularze korzystają z natywnych selektorów Discorda. Kalendarz terminów przyszłych obejmuje najbliższy rok, standardowa godzina ma krok pięciu minut; dokładne minuty dostępne w skrótach slash. Powiadomienia klubowe wysyłane są przy aktywnej rundzie, do pięciu subskrybentów na cykl harmonogramu; nieudany DM nie blokuje głosowania w kanale. Odłożenie dostarczonego przypomnienia tworzy nowe jednorazowe przypomnienie, nie zmienia cyklu oryginału. Przy cyklu miesięcznym brakujący dzień jest zastępowany ostatnim dniem miesiąca; cykle zachowują czas polski. Import podglądowy nie modyfikuje zapisanych danych do zatwierdzenia. Open Library pokazuje do 25 wydań w odpowiedzi na żądanie, preferując polskie spośród zwróconych wydań. Nie jest to pełny katalog wszystkich wydań. Goodreads RSS i LubimyCzytać nie są częścią tej iteracji.

Testy automatyczne obejmują reguły danych, nie renderowanie formularzy przez klienta Discorda. Przed produkcyjnym udostępnieniem wykonaj powyższe testy na Discordzie.

## 0.4 Stability & Performance (development)

See [stability and migration runbook](docs/stability-performance.md) for architecture, configuration, CI load scenarios and remaining production acceptance gates. JSON stays the default until explicit migration.

## Production Foundations (0.5 technical iteration)

See [production foundations runbook](docs/production-foundations.md) for owner-scoped libraries, PostgreSQL v2 migration, explicit multi-guild allowlist, backup restore and load/soak testing. JSON remains compatible for a single guild. Multi-guild requires PostgreSQL.
