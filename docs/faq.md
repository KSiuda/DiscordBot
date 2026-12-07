# FAQ i rozwiązywanie problemów

## Nie widzę komendy lub przycisku

Sprawdź /pomoc (jeśli dostępna), czy moduł jest włączony, właściwą rolę i wymagania nadrzędne. Poczekaj na synchronizację komend i odśwież klienta. Gdy wszystkie funkcje czytelnicze są wyłączone, /oaza może nie być rejestrowana.

## Bot znika zaraz po zaproszeniu

Sprawdź Dziennik audytu serwera Discord. Zabezpieczenia antyraidowe mogą automatycznie zbanować niezweryfikowaną aplikację. Jeśli tak się stało, administrator serwera może odbanować OazaBota, dodać wyjątek zgodnie z zasadami swojego zabezpieczenia i zaprosić go ponownie. Nie nadawaj botowi Administrator w ramach diagnostyki. Następnie operator autoryzuje serwer przez /admin/servers. Sam brak autoryzacji nie powoduje opuszczenia serwera.

## Bot nie tworzy wątku

Sprawdź konfigurację kanału w /administracja → Automatyczne wątki i uprawnienia Create Public Threads, View Channel, Read Message History i Send Messages in Threads. Odpowiedzi, boty i wiadomości wewnątrz wątku nie uruchamiają automatyzacji. [Instrukcja](/docs/automation).

## Nie dochodzą wiadomości prywatne

Zezwól na DM z serwera. Sprawdź cykl, termin i stan w panelu. Przypomnienia nie są gwarantowanym alarmem.

## Nie widzę książki lub profilu

Katalog zewnętrzny nie obejmuje wszystkich wydań; dodaj ręcznie. Profil innej osoby wymaga jej zgody. [Biblioteczka](/docs/library) i [Profile](/docs/profile).

## Panel operatora zwraca 404 lub nie pozwala się zalogować

Użyj HTTPS. Sprawdź Dashboard__PasswordHash (64 znaki HEX) i restart po zmianie. Do logowania wpisuj oryginalne hasło, nie hash. HTTP 429 oznacza limit prób. ERR_CONNECTION_RESET może oznaczać niedziałające TLS; sprawdź certyfikat i /health/live. [Hosting](/docs/hosting).

## Bot jest offline lub readiness zwraca 503

Sprawdź /health/live, /health/ready i logi hostingu. Jeśli live działa, ready 503 może oznaczać brak gotowości Discorda, bazy lub zakresu serwera. Zielony CI nie gwarantuje działania produkcji. [Procedury awaryjne](/docs/runbook).

## Jak zgłosić problem?

Podaj datę i godzinę, komendę, nazwę przycisku, rolę (bez danych osobowych), oczekiwany i rzeczywisty wynik oraz zanonimizowany zrzut. Nie udostępniaj tokenów, haseł, hashy, cookies, connection stringów ani eksportów danych. Po niejednoznacznym błędzie publikacji sprawdź kanał przed ponowieniem.
