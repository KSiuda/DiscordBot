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

## Roadmapa

- v0.2: ustawienia archiwizacji, Starboard, przypomnienia.
- v0.3: feed konkursów literackich.
- v0.4: bingo, biblioteczki, recenzje, klub książki.
- v0.5: sprinty pisarskie i beta-czytelnicy.


## Moduły v0.2

Wszystkie odpowiedzi na komendy są prywatne, a powiadomienia i posty publiczne nie pingują użytkowników ani ról. Stary plik kanałów pozostaje bez zmian; nowe dane są w pliku obok niego z sufiksem .community.json. Wykonaj kopię obu plików. Nie uruchamiaj dwóch instancji na tym samym serwerze. Nie trzeba włączać Message Content Intent. Nowe moduły są domyślnie nieaktywne do skonfigurowania.

| Moduł | Komendy |
|---|---|
| Auto Threads | /autothread settings kanal nazwa minuty powitanie; szablony {user}, {channel}; 60/1440/4320/10080 minut |
| Starboard | /starboard ustaw zrodlo tablica prog, status, wylacz |
| Przypomnienia | /przypomnienie dodaj minuty tekst, grupowe kanal minuty tekst, lista, anuluj id |
| Pytanie dnia | /pytaniednia dodaj tekst, lista, usun numer, ustaw kanal godzina, wylacz |
| Role | /role dopuszcz rola, zablokuj rola, wez rola, oddaj rola, lista |
| Biblioteczka | /biblioteczka dodaj tytul autor strony, lista, usun id, statystyki rok |
| Klub książki | /klub proponuj tytul autor, lista, otworz, glosuj id, zamknij, reset, wydarzenie nazwa start minuty miejsce |

Dodatkowe uprawnienia bota: Send Messages in Threads (powitania), Manage Roles (tylko role zainteresowań, poniżej roli bota i bez uprawnień), Create Events (natywne wydarzenia Discorda). Nie nadawaj Administrator. Administratorzy konfigurują moduły; zwykli użytkownicy wybierają dopuszczone role, prowadzą prywatne biblioteczki, ustawiają przypomnienia i głosują. Starboard przelicza gwiazdki po dodaniu/usunięciu reakcji; publikuje link do oryginału, nie kopiuje treści, aktualizuje istniejący wpis i usuwa go poniżej progu. Wybierz źródło o widoczności odpowiedniej dla tablicy. Wstępnie jedna para kanałów; brak automatycznego backfillu i obsługi masowego usuwania reakcji. Liczone są wszystkie gwiazdki Discorda (również własne i botów). Po zmianie źródła/tablicy stare wpisy zostają. 

Przypomnienia i pytania sprawdzane co 30 sekund; prywatne przypomnienia wymagają dostępnych DM. Po trzech nieudanych próbach przypomnienie usuwane jest z kolejki i błąd trafia do logów. Po przerwie pytanie może pojawić się później tego samego dnia, przypomnienia są nadrabiane. Dostarczanie jest best-effort: awaria między wysłaniem i zapisem może spowodować duplikat; po anulowaniu równocześnie z wysyłką wiadomość może jeszcze dotrzeć. Biblioteczka zapisuje przeczytane książki ręcznie, lista pokazuje ostatnie 20, statystyki obejmują cały rok. Klub: jedna runda, jeden zmienialny głos na osobę, wyniki z remisami; wydarzenia z datą z offsetem, np. 2027-01-15 18:00 +01:00.

### Test akceptacyjny po wdrożeniu

1. Sprawdź stare /autothread list i enable, skonfiguruj szablon i powitanie, wyślij wiadomość.
2. Ustaw starboard na dwóch publicznych kanałach testowych z progiem 2; dodaj i usuń gwiazdki.
3. Ustaw przypomnienie za minutę (DM i kanałowe), sprawdź dostarczenie i anulowanie.
4. Dodaj pytanie, ustaw najbliższą godzinę, sprawdź pojedynczą publikację.
5. Utwórz rolę bez uprawnień, poniżej bota, dopuść ją i sprawdź dodanie oraz usunięcie zwykłym kontem; sprawdź odmowę dla roli z uprawnieniami.
6. Zapisz książkę, sprawdź statystyki i brak dostępu do wpisów innego konta.
7. Dodaj dwie propozycje, otwórz głosowanie, zmień głos, zamknij rundę, utwórz wydarzenie.
8. Zrestartuj aplikację, sprawdź konfigurację i dane. Sprawdź /health/ready. Testy jednostkowe nie zastępują tych testów Discord API.
