# Integralność rejestru usunięć — projekt wdrożenia

Status: implementacja w roboczym PR, obejmuje komponent, migrację biblioteczną i integrację runtime/restore; nie jest aktywna na produkcji. Nie zmieniaj konfiguracji hostingu przed ukończeniem procedury operatorskiej i izolowanej akceptacji.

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

Przed podłączeniem komponentu do produkcji:

- zaprojektować jawne przyjęcie istniejących intencji i porównanie z aktualnymi cutoffami bazy;
- dokończyć narzędzia operatorskie do migracji i zweryfikować odtwarzanie z niezależnym checkpointem; nie włączać przez zwykły deploy;
- ustalić procedurę odzyskiwania niezakotwiczonego ogona i przerwanej inicjalizacji;
- sprawdzić konfigurację ścieżek, uprawnienia, niezależne kopie i faktyczne zachowanie hostingu;
- przetestować integrację z replay, selektywnym usuwaniem, restore oraz awarią w każdym punkcie zapisu.

Powiązane: [Issue #37](https://github.com/KSiuda/OazaBot/issues/37).

## Kontrolowana migracja offline

`LegacyErasureLedgerMigration.Inspect` zwraca jedynie liczbę rekordów i deterministyczny skrót inwentarza (nazwy i skróty oryginalnych bajtów). Zatrzymaj wszystkie procesy zapisujące; porównaj zawartość ze znanym kompletnym backupem i cutoffami aktualnej bazy przed zatwierdzeniem wyniku. Sama zgodność skrótu nie udowadnia, że stary rejestr był kompletny przed inspekcją.

`Migrate` wymaga zatwierdzonego inwentarza, odrębnego pustego katalogu docelowego, nieistniejącego niezależnego checkpointu i nowego jawnego identyfikatora. Waliduje wszystkie pliki (również odrzuca pozostałości przerwanego zapisu), zachowuje identyfikatory, zakresy, czasy i serwery oraz ponownie sprawdza źródło. Nie modyfikuje źródła i nie przełącza konfiguracji. Niepomyślna migracja oznacza zakaz aktywacji docelowego katalogu, nawet jeżeli jego lokalny łańcuch jest spójny. Nie usuwaj starego rejestru. Pusty stary katalog nie jest dowodem braku wcześniejszych usunięć.

To biblioteczny komponent migracji; polecenia operatorskie, porównanie z aktualną bazą i aktywacja pozostają odrębnymi bramkami.

## Integracja z aplikacją

Nowy tryb używa `Storage__ErasureLedgerPath`, `Storage__ErasureCheckpointPath` i `Storage__ErasureLedgerId` razem. Niepełna konfiguracja nie przechodzi do starego formatu. `Storage__ErasureLedgerVerified` nadal kontroluje akceptowanie nowych intencji, nie replay. Stara konfiguracja runtime pozostaje tymczasowo kompatybilna do czasu kontrolowanego cutover; brak jawnie zweryfikowanego starego katalogu powoduje błąd zamiast tworzenia nowego. Polecenie restore wymaga już nowego formatu i zgodnego checkpointu. Nie wolno używać nieaktualnego celu migracji do restore w czasie gdy bot nadal zapisuje stary rejestr. Przed przełączeniem konieczna jest przerwa w zapisach oraz kontrola cutoffów; po aktywacji nie wolno przywracać starej konfiguracji lub starego binarium. Niezależna ochrona konfiguracji i checkpointu to warunek wdrożenia.
