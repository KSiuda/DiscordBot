# Integralność rejestru usunięć — projekt wdrożenia

Status: jeden docelowy format rejestru, bez migracji i obsługi formatu testowego. Wdrożenie wymaga przygotowania nowego rejestru oraz niezależnego checkpointu.

## Format

- Jawna inicjalizacja pustego katalogu, losowy identyfikator rejestru, wersja formatu.
- Jeden plik nagłówka i numerowane, niezmienne rekordy intencji. Każdy rekord zawiera identyfikator, numer, skrót poprzedniego rekordu i intencję.
- Niezależny checkpoint zawiera identyfikator, liczbę rekordów i SHA-256 ostatniego zapisanego rekordu (dla pustego rejestru: nagłówka).
- Otwieranie wymaga oczekiwanego identyfikatora, kompletnego inwentarza, prawidłowej sekwencji, treści i zgodności skrótu końcowego. Niczego nie inicjalizuje ani nie naprawia automatycznie.

## Kolejność zapisu

1. Zapisz intencję do pliku tymczasowego, opróżnij bufory pliku i przenieś go na ścieżkę docelową bez nadpisania.
2. Zapisz nowy checkpoint i zastąp poprzedni na ścieżce checkpointu.
3. Dopiero po sukcesie obu operacji można wykonać transakcję usunięcia danych.
4. Po awarii zapisu obiekt odmawia kolejnych odczytów i zapisów. Brak pliku, nadmiarowy ogon albo niezgodność oznacza konieczność weryfikacji operatora. Nie odrzucaj automatycznie intencji ani nie cofaj checkpointu.

Flush pliku i rename nie gwarantują trwałości metadanych katalogu po utracie zasilania na każdym systemie plików. Weryfikacja podczas otwierania wykrywa niespójny stan, nie gwarantuje automatycznego odzyskania. To komponent dla jednego piszącego procesu, nie rozproszony protokół blokowania.

## Ograniczenia i kolejne bramki

Checkpoint musi być niezależnie chroniony przed utratą i cofaniem. Dwie ścieżki na tym samym woluminie nie stanowią same w sobie niezależnego backupu. Jednoczesny rollback poprawnego rejestru i odpowiadającego mu checkpointu nie jest wykrywalny przez lokalne hasze. Potrzebny jest zaufany niezależny świadek i weryfikacja operacyjna. Skróty nie zapewniają uwierzytelnienia wobec podmiotu mającego zapis do obu lokalizacji.

## Jednorazowa inicjalizacja

Dotychczasowe rekordy rejestru były syntetycznymi danymi testowymi, zgodnie z informacją operatora. Nie implementujemy migracji ani obsługi starego formatu. Nie resetuj istniejącego rejestru, który zawiera rzeczywiste intencje usunięcia. Przed inicjalizacją nowego rejestru potwierdź, że odtwarzalne kopie nie wymagają ochrony przez żadne wcześniejsze rzeczywiste intencje.

1. Zatrzymaj wszystkie procesy zapisujące. Przygotuj nowy pusty, trwały, prywatny katalog i niezależną lokalizację checkpointu (istniejący katalog nadrzędny; plik jeszcze nie istnieje).
2. Ustaw `Storage__ErasureLedgerPath`, `Storage__ErasureCheckpointPath` i `Storage__ErasureLedgerId` (nowy GUID). Nie ustawiaj tych ścieżek wewnątrz katalogu aplikacji. Nie umieszczaj checkpointu w katalogu rejestru ani w tym samym zestawie odtwarzanych kopii.
3. Uruchom z docelowego wydania i konfiguracji:

   ```bash
   dotnet OazaBot.dll --initialize-erasure-ledger
   ```

4. Sprawdź zapis, restart, replay, izolację serwerów i restore na odizolowanych danych. Dopiero po akceptacji ustaw `Storage__ErasureLedgerVerified=true` i uruchom bota. Wszystkie trzy ustawienia muszą być obecne przy normalnym uruchomieniu, jeśli rejestr jest skonfigurowany. Bez żadnych ustawień i przy wyłączonej bramce nowe usunięcia są niedostępne.
5. Przy niekompletnej konfiguracji, utracie checkpointu lub niespójności uruchomienie/restore kończy się błędem. Nie twórz ponownie pustego rejestru, nie cofaj ustawień ani checkpointu, zabezpiecz stan i odtwórz brakujące informacje z niezależnych źródeł.

Inicjalizacja nie odczytuje ani nie usuwa starych plików. Jest to osobna operacja bez uruchamiania Discorda. Restore zawsze wymaga poprawnego, aktualnego rejestru i checkpointu. Wstrzymaj automatyczny deployment do czasu przygotowania konfiguracji nowego wydania; nie wdrażaj wersji w trakcie tej operacji.

Powiązane: [Issue #37](https://github.com/KSiuda/OazaBot/issues/37).
