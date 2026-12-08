# Operator: pierwsze wdrożenie i hosting

Dla operatora instancji, nie administratora kolejnego serwera. Jeśli chcesz tylko zaprosić istniejącego bota, przejdź do [instalacji](/docs/installation).

## Pierwsze uruchomienie na MonsterASP — operator

1. Przygotuj aplikację Discord w Developer Portal (Bot, Installation → Guild Install, zakresy bot oraz applications.commands), jej token i ID głównego serwera. Zaproś bota na główny serwer z minimalnymi potrzebnymi uprawnieniami. Message Content Intent nie jest wymagany.
2. Przygotuj witrynę z ASP.NET Core/.NET 10 i PostgreSQL. Poproś support MonsterASP o AlwaysRunning dla tej witryny (Premium; włączane na zgłoszenie). Używaj pojedynczej instancji procesu. Dla obsługi wielu serwerów PostgreSQL jest wymagany.
3. W MonsterASP otwórz Websites → swoją witrynę → Scripting → Environment variables. Ustaw Discord__Token, Discord__GuildId, Storage__Provider=Postgres i ConnectionStrings__OazaBot. W środowisku produkcyjnym nie ustawiaj Development. Pozostałe zmienne, trwałe katalogi kopii i rejestr usuwania danych opisuje [dokumentacja techniczna](/docs/technical). Nie włączaj Storage__ErasureLedgerVerified bez wykonania opisanej tam weryfikacji.
4. Przygotuj Web Deploy w panelu hostingu i skonfiguruj w GitHub Actions sekrety repozytorium WEBSITE_NAME, SERVER_COMPUTER_NAME, SERVER_USERNAME, SERVER_PASSWORD według danych wdrożeniowych witryny (SERVER_COMPUTER_NAME jest bazowym adresem usługi Web Deploy; workflow sam dokleja /msdeploy.axd i parametr site). Ustaw zmienną repozytorium DEPLOY_ENABLED=true dla automatycznego wdrażania po push do main. Możesz również ręcznie uruchomić workflow CI z gałęzi main.
5. W GitHub Actions sprawdź, czy dla oczekiwanego commita zakończyły się sukcesem zarówno build, jak i deploy, w szczególności krok Deploy via Web Deploy. Po Web Deploy krok Warm up application and verify bot readiness wywołuje HTTPS /health/ready, budzi aplikację i ponawia sprawdzenie aż bot będzie gotowy lub zostanie przekroczony ograniczony budżet prób. Nie trzeba otwierać strony ręcznie. Zielone CI z pominiętym deploy nie oznacza aktualizacji hostingu. Jeśli test gotowości nie przejdzie, pliki mogły już zostać opublikowane; sprawdź logi zamiast zakładać rollback.
6. Zapisz konfigurację środowiska i w Scripting użyj Restart application (AppPool), aby aplikacja odczytała nowe wartości. Samo dodanie sekretu nie wymaga kolejnej publikacji kodu.

## HTTPS — obowiązkowe dla panelu operatora

1. W MonsterASP wybierz Websites → swoją witrynę → HTTPS.
2. Włącz Enable HTTPS dla właściwej domeny (np. oazabot.runasp.net) i zatwierdź certyfikat Let's Encrypt. Na planie Premium operator wykonuje to samodzielnie.
3. Sprawdź, czy domena ma oznaczenie HTTPS, a panel pokazuje Secured 1 of 1 domain (dla jednej domeny). Certyfikat jest odnawiany automatycznie.
4. Aktywacja certyfikatu może być widoczna od razu, lecz według MonsterASP HTTPS może potrzebować do 10 minut, aby działać niezawodnie. Sprawdź adres z prefiksem https://. W tym czasie nie wymuszaj przekierowania.
5. Po potwierdzeniu odpowiedzi HTTPS na /health/live i /docs włącz Force redirect to HTTPS → Enabled. Sprawdź przekierowanie z HTTP na HTTPS. Nie trzeba ponownie wdrażać kodu z powodu samego certyfikatu.

Instrukcja dostawcy: [HTTPS w MonsterASP](https://help.monsterasp.net/domains-https/https/lets-encrypt).

## Pierwsze logowanie do panelu operatora

Panel /admin jest pojedynczym kontem operatora hostingu, odrębnym od ról administratora Discorda. Nie ma nazwy użytkownika ani rejestracji. Domyślnie panel zwraca 404, dopóki nie skonfigurujesz poprawnego hasha i nie wejdziesz przez HTTPS.

Uruchom lokalnie poniższy skrypt w Windows PowerShell 5.1 lub PowerShell 7. Generuje silne losowe hasło i jego hash SHA-256. Każde uruchomienie tworzy nową parę.

```powershell
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$password = [BitConverter]::ToString($bytes).Replace("-", "")
$sha = [System.Security.Cryptography.SHA256]::Create()
$hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($password))).Replace("-", "")
$sha.Dispose()
Write-Host "HASLO DO LOGOWANIA (zapisz w menedzerze hasel):"
Write-Host $password
Write-Host "HASH DO Dashboard__PasswordHash (MonsterASP):"
Write-Host $hash
```

- HASLO DO LOGOWANIA ($password) zapisz w menedżerze haseł. To tę wartość podajesz w formularzu /admin oraz przy potwierdzaniu aktywacji/dezaktywacji serwera.
- HASH ($hash) skopiuj wyłącznie do wartości zmiennej Dashboard__PasswordHash w MonsterASP → Scripting → Environment variables. Ma dokładnie 64 znaki szesnastkowe, bez cudzysłowów, spacji i dodatkowych wierszy. Hasło wygenerowane tym skryptem również ma 64 znaki — nie rozróżniaj ich na podstawie długości.
- Zrestartuj aplikację w panelu hostingu. Otwórz HTTPS /admin (na obecnym hostingu: https://oazabot.runasp.net/admin), wpisz oryginalne hasło, nie hash. Aplikacja sama oblicza SHA-256.
- Jeśli hasło zostało zgubione, nie próbuj odzyskiwać go z hasha: wygeneruj nową parę, zapisz hasło, podmień hash, zrestartuj. Zmiana hasha unieważnia dotychczasowe sesje.

Nie publikuj hasła, hasha, tokena, connection stringa ani zrzutów z odsłoniętymi sekretami. Jeśli konto jest już skonfigurowane i działa, nie generuj nowych danych przy dodawaniu kolejnego serwera.

## Test po wdrożeniu i rozwiązywanie problemów

- HTTPS /health/live — oczekiwane HTTP 200, status alive; potwierdza odpowiedź procesu.
- HTTPS /health/ready — oczekiwane HTTP 200, status ready; 503/not-ready wymaga sprawdzenia Discorda, bazy i aktywnych serwerów.
- HTTPS /docs — publiczne instrukcje; nie wymagają hasła.
- HTTPS /admin — niezalogowany operator powinien zobaczyć formularz (możliwe przekierowanie do /admin/login). Po poprawnym haśle sprawdź panel i /admin/servers.
- ERR_CONNECTION_RESET przy HTTPS — sprawdź certyfikat i odczekaj czas propagacji podany wyżej. Jeśli problem nie ustąpi, sprawdź Logs i Resource w MonsterASP, przetestuj inną sieć i w razie potrzeby skontaktuj się z hostingiem. Nie obchodź zabezpieczeń TLS.
- HTTP 404 dla /admin przy działającym /health/live — sprawdź HTTPS, dokładną nazwę Dashboard__PasswordHash, format 64 znaków HEX i restart po zmianie. Jeśli wszystkie warunki są spełnione, sprawdź, czy aplikacja widzi żądanie jako HTTPS i czy najnowszy deploy rzeczywiście się odbył.
- „Nieprawidłowe dane logowania” — formularz jest dostępny; sprawdź, czy podajesz $password, nie $hash, oraz czy obie wartości pochodzą z tego samego uruchomienia skryptu. Hasło jest wrażliwe na wielkość liter. Jeśli nie masz oryginalnego hasła, wykonaj rotację.
- HTTP 429 podczas logowania — limit 8 prób na minutę na adres IP widoczny dla serwera; odczekaj przed kolejną próbą. Uwierzytelnione operacje mają osobne budżety odczytu i zapisu.
- Po zakończeniu sprawdź komendy na głównym serwerze Discord. Udany deploy nie zastępuje testów na żywo; wykonaj [checklistę akceptacji](/docs/acceptance).


## Następne kroki

- [Panel operatora](/docs/operator)
- [Dokumentacja techniczna](/docs/technical)
- [Procedury awaryjne](/docs/runbook)
