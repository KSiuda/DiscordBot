# Dokumentacja techniczna i eksploatacja

OazaBot — kandydat do wersji 1.0, zakres funkcjonalny ukończony. Akceptacja na Discordzie i hostingu jest nadal wymagana. Repozytorium: [KSiuda/DiscordBot](https://github.com/KSiuda/DiscordBot). CI #584 dla commita 77ee2e3 zakończył build i Web Deploy sukcesem; nie zastępuje to akceptacji na żywo.

## Architektura

.NET 10, ASP.NET Core, Discord.Net 3.20.2, EF Core/Npgsql 10.0.3. Jeden proces obsługuje gateway Discord, prywatne panele, harmonogramy, katalogi i małą aplikację HTTP. Nie używa Message Content Intent; rejestruje komendy aplikacji na jawnie skonfigurowanych serwerach. FeatureDependencies centralizuje pełne zależności modułów i opis warunków konfiguracji, a FeatureAccessService wymaga wszystkich reguł nadrzędnych przy operacji. Plan komend jest przeliczany co około 15 sekund i synchronizowany tylko przy zmianie zestawu/audience lub ponownym połączeniu; porównanie nie zawiera danych użytkowników. Awaria synchronizacji nie znosi sprawdzania dostępu w handlerach. Natywne per-role uprawnienia Discorda pozostają w gestii administratora; usunięcie i odtworzenie komendy może wymagać ponownego ustawienia jej override.

- GuildRuntimeRegistry: oddzielny zakres konfiguracji, magazynu, paneli i harmonogramów dla każdego serwera. Maks. dziesięć aktywnych i pięćdziesiąt zachowanych zakresów; autoryzacja przez operatora, nie publiczny onboarding.
- CommunityStore: serializowane transakcje stanu per serwer, migawki i fencing rewizji PostgreSQL. LibraryRepository: asynchroniczne transakcje per właściciel, klucz scope/owner/id, liczniki zachowujące high-water.
- SocialPartitions: profile, grupy Buddy Read, plansze, wyzwania, konkursy, głosowania TBR i dziennik; wpisy bingo osobno. Zapisuje zmienione partycje. JSON pozostaje alternatywą jednoserwerową.
- InteractionDispatcher: ograniczone współbieżne operacje i tempo interakcji, deduplikacja w obrębie procesu. Przyjęte zadania są śledzone, a zatrzymanie zamyka dopływ nowych operacji przed oczekiwaniem na zakończenie aktywnych zadań. Limit oczekiwania 15 sekund nie anuluje samych handlerów; po przekroczeniu limitu proces może zakończyć się z niezakończonymi operacjami. Nieobsłużony błąd skutkuje próbą odpowiedzi lub follow-up po wcześniejszym ACK, z prośbą o sprawdzenie stanu przed ponowieniem. Komunikat nie zawiera wyjątków ani prywatnych danych; nie ponawiamy niepotwierdzonej odpowiedzi. Rezerwacje publikacji chronią przed nieświadomymi duplikatami. Brak gwarancji exactly-once na zewnętrznym API.
- ErasureLedger: osobny trwały rejestr intencji usunięcia. Bramka właściciela, blokada starych paneli, odtwarzanie intencji przed dopuszczeniem serwera.
- BookCatalog: Google Books i Open Library, ograniczone żądania, bez przekazywania identyfikatora użytkownika do katalogu.

## Uruchomienie lokalne

Wymagane SDK .NET 10. Stwórz osobną aplikację Discord i serwer testowy, zainstaluj bota ze scope bot i applications.commands. Minimalne uprawnienia zależą od funkcji; nie używaj Administrator.

```bash
dotnet user-secrets set "Discord:Token" "<token testowy>" --project src/OazaBot
dotnet user-secrets set "Discord:GuildId" "<ID serwera testowego>" --project src/OazaBot
dotnet run --project src/OazaBot
dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release --filter "Category!=PostgreSQL&Category!=Soak"
```

Testy PostgreSQL uruchamiaj na osobnej, jednorazowej bazie po ustawieniu `OAZA_TEST_POSTGRES` (connection string):

```bash
dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release --filter "Category=PostgreSQL"
```

Długotrwały test wymaga dodatkowo `OAZA_SOAK_SECONDS` (1–86400 sekund) oraz filtra `Category=Soak`. Brak konfiguracji wybranego scenariusza jest błędem, a nie zaliczonym testem. Nie uruchamiaj tych scenariuszy na produkcji.

Dla user secrets ustaw ASPNETCORE_ENVIRONMENT=Development. Sekrety trzymaj poza repozytorium i logami. Testuj na osobnym magazynie danych.

## Konfiguracja hostingu

MonsterASP: witryna ASP.NET Core .NET 10, AlwaysRunning, połączenie WSS do gateway Discord i HTTPS do API. Użyj jednej instancji, bez równoległych replik. Zmienne środowiskowe:

- Discord__Token, Discord__GuildId — wymagane.
- Discord__AdditionalGuildIds — jednorazowa migracja dotychczasowej listy do PostgreSQL przy pierwszym uruchomieniu nowej wersji. Potem lista jest zarządzana przez /admin/servers; nie dopisuj ID do zmiennej.
- Storage__Provider — Json (domyślnie) lub Postgres.
- Storage__Path — ścieżka trwała, zapisywalna, poza wwwroot i plikami nadpisywanymi podczas wdrożenia. W trybie JSON zachowaj także plik .community.json.
- ConnectionStrings__OazaBot — połączenie do PostgreSQL, z zabezpieczeniem TLS odpowiednim dla hostingu.
- Storage__ImportLegacyJson oraz Storage__LegacyGuildId — tylko przy kontrolowanej migracji danych starego serwera, po udanej migracji usuń flagę.
- Storage__BackupPath — prywatny katalog kopii, niezależne kopie poza hostem.
- Storage__ErasureLedgerPath, Storage__ErasureLedgerVerified, Storage__ErasureCheckpointPath i Storage__ErasureLedgerId — patrz procedura prywatności i [instrukcja inicjalizacji rejestru](https://github.com/KSiuda/OazaBot/blob/main/docs/erasure-ledger-integrity.md); nie włączaj w ciemno.
- Books__GoogleApiKey — opcjonalny klucz katalogu.
- Dashboard__PasswordHash — SHA-256 silnego, losowego hasła operatora, odrębnego od innych sekretów.
- Monitoring__Key — odrębny sekret dostępu do metryk, przekazywany nagłówkiem X-Monitoring-Key.

Nie pokazuj rzeczywistych wartości zmiennych w dokumentacji ani zrzutach ekranu.

W MonsterASP zmienne ustawiaj w Websites → witryna → Scripting → Environment variables; po zmianie użyj Restart application (AppPool). W HTTPS aktywuj certyfikat dla domeny, zweryfikuj HTTPS na /health/live i dopiero później wymuś przekierowanie. Pełna procedura pierwszego wdrożenia, generowania hasła (PowerShell 5.1/7) oraz diagnostyka: [Instalacja](/docs/installation). Do /admin wpisuj oryginalne hasło, a nie Dashboard__PasswordHash.

Dla pierwszego wdrożenia zobacz [hosting](/docs/hosting), a dla awarii [procedury operatora](/docs/runbook).

## Serwery Discord

Instrukcja: [Instalacja](/docs/installation). PostgreSQL przechowuje listę w oazabot_guild_enrollments_v1, w zakresie identyfikatora głównego serwera. Pierwsze uruchomienie zasila ją obecnym Discord__GuildId i Discord__AdditionalGuildIds; kolejne ignorują listę dodatkową. Nie zmieniaj głównego ID. Przed aktualizacją zachowaj kopie bazy i konfiguracji. Operator autoryzuje wyłącznie rzeczywiście dołączone serwery. Nowe zakresy odtwarzają rejestr usunięć przed dopuszczeniem interakcji. Zatrzymanie zamyka dopływ operacji, anuluje pracowników i opróżnia kolejkę; rozpoczęte już operacje mogą się zakończyć. Wznowienie nie nakłada dwóch generacji. Kopie i obsługa prywatności zachowanych zakresów działają po dezaktywacji. W trybie JSON nadal tylko główny serwer. Native backup PostgreSQL obejmuje tabelę autoryzacji; logiczny eksport per guild nie obejmuje autoryzacji, więc po odtworzeniu do nowej bazy weryfikuj i przywracaj listę operatora świadomie, bez automatycznej reaktywacji starych serwerów. Zachowuj rejestr usunięć niezależnie.

## CI, publikacja i stan usługi

```bash
dotnet publish src/OazaBot/OazaBot.csproj -c Release -o publish
```

Workflow CI buduje, uruchamia osobno szybkie testy i scenariusze PostgreSQL, publikuje raporty TRX oraz artefakt aplikacji. Osobny job format weryfikuje formatowanie C# w obu projektach; błędy blokują deployment. Przed commitem wykonaj `dotnet format whitespace` dla projektów src/OazaBot i tests/OazaBot.Tests, w razie potrzeby ponów i sprawdź wynik z `--verify-no-changes`. Etapy jakości: [Engineering Excellence](https://github.com/KSiuda/OazaBot/blob/main/docs/engineering-roadmap.md). Web Deploy na main po push wymaga DEPLOY_ENABLED=true; ręczny workflow_dispatch na main również uruchamia wdrożenie. Sprawdź osobno build i deploy, nie tylko status całego workflow. Po Web Deploy ten sam job budzi witrynę przez HTTPS /health/ready i wymaga odpowiedzi JSON status=ready, z ograniczonymi ponowieniami. Zielony deploy potwierdza publikację i gotowość Discorda oraz magazynu w chwili sprawdzenia, nie działanie każdego modułu. Błąd gotowości nie cofa opublikowanych plików.

- [Strona bota](/) i [publiczna dokumentacja](/docs) — nie wymagają logowania.
- [/health/live](/health/live) — proces odpowiada.
- [/health/ready](/health/ready) — gotowość rejestru serwerów i Discorda; 503 oznacza brak gotowości.
- /health/metrics — chronione metryki; nie ujawniaj klucza.
- [/admin](/admin) — prywatny panel operatora, dostępny po konfiguracji hasha i przez HTTPS.

Panel operatora pokazuje stan procesu i serwerów, metryki i zagregowane dane. Pozwala konfigurować integracje/opcje oraz zarządzać usuwaniem danych bez przeglądania prywatnych rekordów. Sesja Secure, HttpOnly, SameSite Strict, czas 2 h, ochrona antiforgery i limity; pojedyncze konto operatora, nie Discord OAuth. Przy zmianie hasha poprzednie sesje są unieważniane. Nie wyłączaj wymogu HTTPS.

Workflow Availability check (`.github/workflows/health-check.yml`) sprawdza live i ready przez HTTPS co 30 minut (17 i 47 minuta godziny), z ponowieniami. Może być uruchomiony ręcznie; powiadomienia zależą od ustawień GitHuba, a harmonogram nie gwarantuje SLA. Jest to niezależny monitoring, nie mechanizm startu po deployu. AlwaysRunning w planie Premium włącza support MonsterASP na zgłoszenie.

## Kopie, migracja i odtworzenie

Przed migracją zatrzymaj poprzednią instancję, wykonaj prywatne kopie, sprawdź ID źródłowego serwera. Migracja biblioteczek v2 działa transakcyjnie; nie uruchamiaj starszego programu ignorującego nowy schemat. Nie zmieniaj GuildId na istniejącym magazynie i nie importuj danych głównego serwera do dodatkowych.

W PostgreSQL logiczna kopia obejmuje stan społeczności i wiersze biblioteczek oraz liczniki właścicieli w spójnej transakcji. Zalecane są również natywne kopie/PITR i szyfrowane kopie poza hostem. JSON wymaga kopii obu plików. Backup zawiera dane osobowe: ogranicz dostęp.

Odtwarzaj wyłącznie do pustego, odizolowanego zakresu PostgreSQL, przy zatrzymanym bocie. Ustaw Storage__RestoreGuildId, ConnectionStrings__OazaBot oraz Storage__ErasureLedgerPath, Storage__ErasureCheckpointPath i Storage__ErasureLedgerId zgodne z aktualnym zweryfikowanym rejestrem produkcyjnym. Odtwarzanie bez aktualnego checkpointu jest blokowane. Użyj:

```bash
dotnet OazaBot.dll --restore-backup /private/path/backup.json
```

Program odtwarzania nie uruchamia Discorda. Rejestr musi oczyścić starszą kopię przed dopuszczeniem dostępu. Przy natywnym restore zachowaj ten sam niezależny rejestr i uruchom replay przed użyciem. Nigdy nie odtwarzaj starego rejestru razem ze starą bazą. Utrata lub uszkodzenie rejestru blokuje bezpieczne odtworzenie; nie zastępuj pustym katalogiem.

## Prywatność i rejestr usunięć

/prywatnosc i /moje-dane są dostępne niezależnie od ról. Usuwanie selektywne i pełne działa dopiero po zweryfikowanej konfiguracji rejestru. Ustaw razem ścieżkę rejestru, ścieżkę niezależnego checkpointu i identyfikator. Dla nowej instalacji bez historii rzeczywistych usunięć zainicjalizuj rejestr raz poleceniem `dotnet OazaBot.dll --initialize-erasure-ledger` według instrukcji. Nie wykonuj inicjalizacji ponownie po utracie rejestru. Przed Storage__ErasureLedgerVerified=true upewnij się, że absolutna ścieżka Storage__ErasureLedgerPath jest prywatna, trwała przy deployu, zapisywalna i zabezpieczona ACL; wykonaj niezależną kopię oraz test zapisu, replay i odtworzenia na izolowanym środowisku.

Wyłączenie bramki nowych usunięć nie zwalnia z odtwarzania istniejących intencji. Nie przenoś ani nie kasuj rejestru. Zawiera minimalne ID operacji, serwera i użytkownika, kategorie oraz datę. Nie ma automatycznego skracania retencji bez określenia wieku wszystkich odtwarzalnych kopii.

Operator /admin/privacy: dokładne ID serwera i użytkownika (również byłego członka), powtórzenie ID, wybór kategorii lub całości, USUŃ i hasło operatora. Nie pokazuje prywatnych danych. Usuwanie anuluje lub anonimizuje powiązane dane zgodnie z regułami; pozostawia minimalne zabezpieczenia integralności. Nie usuwa wysłanych wiadomości ani dowolnych danych osobowych wpisanych w cudzy tekst. Żądania przy nieaktywnej bramce wymagają zweryfikowanej procedury operatora.

## Wydajność, awarie i gotowość 1.0

Testy obciążeniowe magazynu używają syntetycznych czytelników oraz izolowanego PostgreSQL, nie publicznego API Discord. Wyniki CI nie wyznaczają pojemności MonsterASP. Długotrwały test OAZA_SOAK_SECONDS=86400 wymaga dedykowanej bazy i OAZA_TEST_POSTGRES; nie jest automatycznie wykonany przez zwykły CI.

Monitoruj readiness, opóźnienie ACK, błędy interakcji, RAM, CPU, zasoby bazy i dysk. Przy konflikcie rewizji sprawdź duplikaty instancji. Przy awarii publikacji sprawdź kanał i identyfikator wiadomości, użyj odzyskiwania rezerwacji; nie wymuszaj ponowienia. Przy awarii DM sprawdź dostęp i logi, przypomnienia są best-effort. Nie udostępniaj publicznie logów zawierających sekrety.

Przed 1.0 wykonaj [checklistę akceptacji](/docs/acceptance), realne testy dwóch ról i serwera, hostingu oraz niezależnej kopii rejestru. Nie oznaczaj wydania jako gotowego na podstawie samego CI.

## Obsługa żądań prywatności

Panel /admin pokazuje stan włączenia rejestru usunięć i kopii. To nie jest certyfikat szyfrowania ani test odtworzenia. Pełny scenariusz akceptacji produkcyjnej: docs/privacy-production-acceptance.md.

Kontakt: discordoazabot@gmail.com. Przy żądaniu byłego użytkownika zweryfikuj tożsamość w proporcjonalny sposób i ustal zakres serwera; nie wymagaj automatycznie skanu dokumentu. Jeśli rejestr usunięć nie jest gotowy, nie obchodź go ręcznym DELETE w produkcji; zabezpiecz zakres, przygotuj rejestr, wykonaj procedurę usuwania, a w razie potrzeby skonsultuj bezpieczny sposób realizacji żądania. Pilnuj terminu odpowiedzi (co do zasady miesiąc zgodnie z RODO). Nie testuj usuwania na danych rzeczywistych czytelników. Nie deklaruj szyfrowania na dysku bez weryfikacji konfiguracji dostawcy. Szczegóły otwartych zadań w repozytorium: docs/legal-publication-checklist.md. Publiczne dokumenty: [polityka prywatności](/privacy) i [regulamin](/terms).

## Materiały historyczne i szczegóły

Starsze runbooki w repozytorium zawierają szczegóły migracji, pomiarów i implementacji, ale mogą opisywać stan wcześniejszej wersji. Niniejsze przewodniki są aktualnym punktem startowym; szczegóły konfiguracji sprawdzaj względem kodu i release checklisty. Nie stosuj historycznych instrukcji restore bez aktualnego rejestru usunięć.

## Gwarancja dostarczania przypomnień

Przed wysłaniem pojedynczego wystąpienia przypomnienia scheduler atomowo przesuwa harmonogram (lub usuwa jednorazowe przypomnienie) oraz zapisuje akcję DM w tej samej transakcji magazynu. Po tej granicy nie wykonuje ponownej wysyłki na poziomie schedulera, również przy nieznanym wyniku wywołania Discorda. Awaria przed wywołaniem Discorda lub jednoznaczne odrzucenie po rezerwacji może skutkować pominięciem wystąpienia; kolejne cykliczne terminy pozostają zachowane. Akcje DM wygasają po siedmiu dniach. To świadomy kompromis: brak automatycznych duplikatów po niejednoznacznym wyniku, nie gwarancja exactly-once ani niezawodnego dostarczenia. Retry transportu Discord oraz odtworzenie starej kopii mogą nadal prowadzić do duplikatów. Błędy przygotowania przed rezerwacją nadal korzystają z ograniczonej polityki ponowień.

Pytanie dnia używa tej samej zasady: przed wysłaniem zapisuje datę lokalną, pozycję w puli i rewizję publikacji. Scheduler oraz ręczne „Opublikuj teraz” konkurują o tę samą rezerwację. Ręczna publikacja może nastąpić przed planowaną godziną i zastępuje automat danego dnia; kolejne świadome ręczne publikacje pozostają dostępne. Nie ponawiamy automatycznie niepotwierdzonej wysyłki, więc w przypadku awarii pytanie może zostać pominięte. Rewizja jest opcjonalnym polem istniejącego stanu, bez migracji schematu PostgreSQL.
