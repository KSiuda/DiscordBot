# Instalacja OazaBota

OazaBot działa na jednej instancji hostingu i korzysta z osobnych danych każdego zaakceptowanego serwera. Nie potrzebujesz nowego tokena, nowej witryny ani osobnej bazy. Operator decyduje, które serwery obsługiwać; samo zaproszenie nie uruchamia funkcji.

## Wybierz właściwą ścieżkę

Jeżeli OazaBot już działa na MonsterASP i chcesz dodać kolejny serwer Discord, przejdź od razu do sekcji „Administrator Discorda: zaproszenie”. Nie zakładaj nowej witryny ani aplikacji Discord, nie generuj kolejnego tokena i nie zmieniaj głównego ID. Poniższe czynności hostingowe wykonuje operator tylko przy pierwszym uruchomieniu instancji lub jej świadomej migracji.

## Pierwsze uruchomienie na MonsterASP — operator

1. Przygotuj aplikację Discord w Developer Portal (Bot, Installation → Guild Install, zakresy bot oraz applications.commands), jej token i ID głównego serwera. Zaproś bota na główny serwer z minimalnymi potrzebnymi uprawnieniami. Message Content Intent nie jest wymagany.
2. Przygotuj witrynę z ASP.NET Core/.NET 10 i AlwaysRunning oraz PostgreSQL. Używaj pojedynczej instancji procesu. Dla obsługi wielu serwerów PostgreSQL jest wymagany.
3. W MonsterASP otwórz Websites → swoją witrynę → Scripting → Environment variables. Ustaw Discord__Token, Discord__GuildId, Storage__Provider=Postgres i ConnectionStrings__OazaBot. W środowisku produkcyjnym nie ustawiaj Development. Pozostałe zmienne, trwałe katalogi kopii i rejestr usuwania danych opisuje [dokumentacja techniczna](/docs/technical). Nie włączaj Storage__ErasureLedgerVerified bez wykonania opisanej tam weryfikacji.
4. Przygotuj Web Deploy w panelu hostingu i skonfiguruj w GitHub Actions sekrety repozytorium WEBSITE_NAME, SERVER_COMPUTER_NAME, SERVER_USERNAME, SERVER_PASSWORD według danych wdrożeniowych witryny (SERVER_COMPUTER_NAME jest bazowym adresem usługi Web Deploy; workflow sam dokleja /msdeploy.axd i parametr site). Ustaw zmienną repozytorium DEPLOY_ENABLED=true dla automatycznego wdrażania po push do main. Możesz również ręcznie uruchomić workflow CI z gałęzi main.
5. W GitHub Actions sprawdź, czy dla oczekiwanego commita zakończyły się sukcesem zarówno build, jak i deploy, w szczególności krok Deploy via Web Deploy. Zielone CI z pominiętym deploy nie oznacza aktualizacji hostingu.
6. Zapisz konfigurację środowiska i w Scripting użyj Restart application (AppPool), aby aplikacja odczytała nowe wartości. Samo dodanie sekretu nie wymaga kolejnej publikacji kodu.

## HTTPS — obowiązkowe dla panelu operatora

1. W MonsterASP wybierz Websites → swoją witrynę → HTTPS.
2. Włącz Enable HTTPS dla właściwej domeny (np. oazabot.runasp.net) i zatwierdź certyfikat Let's Encrypt. Na planie Premium operator wykonuje to samodzielnie.
3. Sprawdź, czy domena ma oznaczenie HTTPS, a panel pokazuje Secured 1 of 1 domain (dla jednej domeny). Certyfikat jest odnawiany automatycznie.
4. Aktywacja certyfikatu może być widoczna od razu, lecz według MonsterASP HTTPS może potrzebować do 10 minut, aby działać niezawodnie. Sprawdź adres z prefiksem https://. W tym czasie nie wymuszaj przekierowania.
5. Po potwierdzeniu odpowiedzi HTTPS na /health/live i /docs włącz Force redirect to HTTPS → Enabled. Sprawdź przekierowanie z HTTP na HTTPS. Nie trzeba ponownie wdrażać kodu z powodu samego certyfikatu.

Instrukcja dostawcy: https://help.monsterasp.net/domains-https/https/lets-encrypt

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
- HTTP 429 podczas logowania — limit 8 prób na minutę; odczekaj przed kolejną próbą.
- Po zakończeniu sprawdź komendy na głównym serwerze Discord. Udany deploy nie zastępuje testów na żywo; wykonaj [checklistę akceptacji](/docs/acceptance).

## Administrator Discorda: zaproszenie

1. Poproś operatora o link instalacyjny istniejącej aplikacji OazaBot. Operator może użyć przycisku Zaproś OazaBota w /admin/servers (bez nadawania dodatkowych uprawnień) lub przygotować link w Discord Developer Portal: Installation → Guild Install, zakresy bot oraz applications.commands.
2. Otwórz link, wybierz swój serwer i zatwierdź. Potrzebujesz Zarządzanie serwerem. Prywatna aplikacja może wymagać zaproszenia przez właściciela aplikacji.
3. Nie nadawaj botowi Administrator. Przyznaj widoczność kanału, historię wiadomości, wysyłanie, osadzanie kart, tworzenie publicznych wątków i wysyłanie w wątkach tam, gdzie używasz modułów. Klubowe wydarzenia wymagają stosownych uprawnień.
4. Podaj operatorowi nazwę oraz ID serwera (Ustawienia użytkownika → Zaawansowane → Tryb deweloperski; prawy klik ikony serwera → Kopiuj ID). Nie przesyłaj tokena ani hasła.

## Operator: autoryzacja kolejnego serwera na MonsterASP

1. Zaloguj się przez HTTPS do [panelu operatora](/admin), używając oryginalnego hasła, nie hasha. Zakładamy działający hosting i wcześniej skonfigurowane konto operatora.
2. Otwórz [Serwery Discord](/admin/servers). Zobaczysz zaproszone serwery oczekujące na autoryzację, aktywne i nieaktywne.
3. Zweryfikuj ID, wpisz AKTYWUJ i hasło operatora. Bot przygotuje izolowany zakres PostgreSQL, odtworzy ewentualne intencje usunięć i uruchomi obsługę. Nie zmienia się token, zmienne środowiskowe ani wdrożenie.
4. Odśwież panel i sprawdź status Aktywny oraz [gotowość](/health/ready). Synchronizacja komend jest okresowa; klient Discord może potrzebować odświeżenia. Jeśli nie ma gotowości, sprawdź połączenie, zaproszenie i logi.
5. Na nowym serwerze użyj /administracja.

Limit: 10 aktywnych serwerów (włącznie z głównym), 50 zachowanych zakresów. Tryb JSON pozostaje jednoserwerowy. Główny serwer jest chroniony przed dezaktywacją i opuszczeniem.

## Konfiguracja na Discordzie

Otwórz /administracja → Role i uprawnienia. Nowe moduły są domyślnie dostępne tylko administracji, dodatkowe opcje w większości wyłączone. Nadaj dostęp do wybranych funkcji, przypisz istniejące kanały w Integracjach, a w Automatycznych wątkach wskaż kanały, które mają działać. Zobacz [przewodnik administratora](/docs/administrator).

Jeśli potrzebujesz tylko automatycznych wątków, ustaw pozostałe moduły na Wyłączone dla wszystkich i nie włączaj niezależnych opcji społecznościowych. Zwykłe komendy czytelnicze nie będą rejestrowane. Prywatność i eksport pozostają dostępne.

## Dezaktywacja, wznowienie i opuszczenie

W panelu Serwery Discord wybierz serwer, wpisz DEZAKTYWUJ i hasło. Nowe operacje modułów są blokowane, pracownicy zatrzymywani, a rozpoczęte operacje mogą dobiec końca. Stan Zatrzymywanie oznacza, że nie wolno jeszcze opuszczać serwera. Po zatrzymaniu pozostają tylko komendy prywatnościowe, dane i kopie. Przypomnienia nie są dostarczane w czasie dezaktywacji; zaległe zwykłe przypomnienia mogą zostać przetworzone po wznowieniu. Dane nie są kasowane.

Aktywuj ponownie, by zachować dotychczasowe ustawienia i dane. Jeśli chcesz usunąć bota z serwera, najpierw dezaktywuj go i poczekaj na stan Nieaktywny. W szczegółach Opuść serwer wpisz OPUSC i hasło. Nie jest to usuwanie danych; operator nadal może obsłużyć zweryfikowane żądania prywatności, a ponowne zaproszenie po dezaktywacji wymaga zgody operatora. Jeśli administrator Discorda sam wyrzuci bota z nadal aktywnego serwera, autoryzacja pozostaje zapisana: operator powinien go dezaktywować, jeśli nie chce automatycznego wznowienia po ponownym zaproszeniu. Brak aktywnego serwera oznacza niegotowość /health/ready do chwili przywrócenia połączenia lub dezaktywacji. Nieautoryzowane zaproszenie można odrzucić przez opuszczenie bez inicjalizowania zakresu.

## Migracja wcześniejszej instalacji

Wymagany jest PostgreSQL. Przy pierwszym uruchomieniu nowej wersji dotychczasowy główny Discord__GuildId oraz Discord__AdditionalGuildIds są importowane do trwałej listy. Nie zmieniaj głównego ID. Po migracji zarządzaj listą z panelu. Kolejne uruchomienia nie importują ponownie starej zmiennej. Wykonaj kopię PostgreSQL i niezależnego rejestru usunięć przed aktualizacją.

Nie jest to publiczna instalacja automatyczna. Rzeczywista akceptacja na dwóch serwerach, ponowne połączenie, restart i testy dezaktywacji pozostają wymagane przed wydaniem 1.0.
