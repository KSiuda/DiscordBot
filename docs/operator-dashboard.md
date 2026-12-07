# Prywatny panel operatora

Adres: https://oazabot.runasp.net/admin

Domyślnie endpoint jest niedostępny (404). Włącz go wyłącznie przez sekret środowiskowy **Dashboard__PasswordHash**: SHA-256 losowego, silnego hasła (minimum 24 znaki; zalecane 32 losowe bajty zapisane hex). Nie używaj hasła do innego serwisu, tokena Discord ani Monitoring__Key.

## Konfiguracja na Windows PowerShell

```powershell
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$password = [BitConverter]::ToString($bytes).Replace("-", "")
$rng.Dispose()
$sha = [System.Security.Cryptography.SHA256]::Create()
$hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($password))).Replace("-", "")
$sha.Dispose()
$password
$hash
```

Zapisz hasło w menedżerze haseł. W MonsterASP wpisz wyłącznie hash do Dashboard__PasswordHash, uruchom ponownie aplikację. Odwiedź HTTPS /admin i zaloguj się hasłem. Zmiana hash unieważnia dotychczasowe sesje.

## Zakres

Panel: gotowość, stan połączenia Discord, uptime, RAM, skumulowany CPU, liczniki interakcji i opóźnienie ACK, liczby przypomnień i oczekujących DM oraz zagregowane dane modułów per serwer. Bez przeglądania treści wiadomości, notatek i prywatnych rekordów czytelników ani sekretów. Integracje i opcje można zmieniać przez /admin/integrations; /admin/privacy obsługuje potwierdzane usuwanie danych z ochroną rejestru. Aktualny przewodnik: [dokumentacja techniczna](technical-guide.md). Odświeżanie ręczne. Liczniki procesu resetują się przy restarcie.

## Bezpieczeństwo i testy

HTTPS jest wymagane, sesja cookie Secure/HttpOnly/SameSite Strict wygasa po 2 godzinach, logowanie i wylogowanie mają ochronę antiforgery; globalne limity 8 logowań i 30 podglądów/min. Brak rejestracji użytkowników. Jest to pojedyncze konto operatora, nie Discord OAuth ani panel dla wszystkich administratorów. Przetestuj: brak sekretu → 404; niezalogowany → login; błędne hasło → brak dostępu; logowanie → podgląd; wylogowanie → ponowny login; zmiana hash → wygaszenie sesji. Na hostingu sprawdź rozpoznawanie HTTPS. Nie wyłączaj wymogu HTTPS w celu obejścia problemu.

Panel nie jest zewnętrznym monitoringiem: gdy aplikacja nie działa, strona również może być niedostępna. /health/live i /health/ready pozostają podstawowymi endpointami. /health/metrics ma oddzielny klucz.

## Zarządzanie serwerami

[/admin/servers](https://oazabot.runasp.net/admin/servers) pokazuje zaproszone, aktywne, nieaktywne i niedostępne serwery. Aktywacja, dezaktywacja i opuszczenie wymagają potwierdzenia oraz hasła operatora. Główny serwer jest chroniony. Nieaktywny zakres nadal ma kopie i obsługę usuwania danych (również po opuszczeniu Discorda). Aktywacja wymaga PostgreSQL. [Instrukcja instalacji](installation-guide.md).
