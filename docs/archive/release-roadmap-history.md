# Roadmapa wydania OazaBot 1.0

## Zasady produktu

- Bot uzupełnia istniejący serwer, nie buduje konkurencyjnych klubów ani forów.
- Funkcje i automatyzacje są niezależnie konfigurowalne. Nowe publikacje publiczne domyślnie wyłączone. Wyłączenie zachowuje dane; brak kanału nie oznacza publikacji w innym miejscu.
- Uczestnictwo dobrowolne; żadnej ręcznej listy uprawnionych do głosowania ani śledzenia obecności głosowej.
- Testy CI nie zastępują prób na rzeczywistym serwerze Discord i weryfikacji hostingu.

## Kolejność

1. Privacy & Data Lifecycle (#17) — weryfikacja niezależnego rejestru usunięć i odzyskiwania na hostingu.
2. Server Integration (#18) — scalone do main w ramach #17; wdrożenie wymaga potwierdzenia.
3. Book Club 2.0 (#19, #20) — implementacja scalona do main; próby produkcyjne pozostają.
4. Connected Books (#21) — implementacja scalona do main; testy na Discordzie pozostają.
5. Community 2.0 (#22) — implementacja scalona do main (CI 262 testy); próby na Discordzie i wdrożenie pozostają.
6. Reading Events — Wyzwania 2.0 (#23, scalone do main), Bingo 2.0 (#24, scalone do main), Pick My Next Read (#25, scalone do main), Czytanki, dziennik i opcjonalna kronika (#26, scalone do main). Zachować istniejące kanały i aktywności.
7. UX & QA — #27 scalone do main (291 testów); rzeczywista akceptacja nadal otwarta.
8. **Documentation & User Experience — obowiązkowa bramka przed 1.0.**
9. Wydanie OazaBot 1.0 — dopiero po zamknięciu powyższych bramek.

## Bramka dokumentacyjna

- Audyt całej dokumentacji repozytorium i strony: spis plików, weryfikacja względem rzeczywistej wersji, usunięcie sprzeczności oraz oznaczenie archiwalnych informacji. README jako aktualny punkt startowy, nie wieloletnia historia instrukcji.
- Podstawowy język polski, naturalne terminy techniczne mogą pozostać angielskie. Spójne nazwy z interfejsem.
- Przewodnik czytelnika: od pierwszego użycia po praktyczne scenariusze biblioteczki, TBR, importu, celów, klubu, odkrywania dyskusji, wyzwań, konkursów, przypomnień i prywatności. Nie tylko lista komend.
- Przewodnik administratora i organizatora: funkcjonalny, dla nietechnicznego odbiorcy; role, delegowanie, kanały, opcjonalne moduły, pełny cykl klubu, zarządzanie automatyzacjami i rozwiązywanie problemów. Przykładowe konfiguracje minimalistyczne, klubowe i rozbudowane.
- Dokumentacja techniczna: architektura, model danych, konfiguracja, migracje, testy, CI/CD, hosting, uprawnienia, bezpieczeństwo, prywatność, backup/restore, rejestr usunięć, ograniczenia i procedury awaryjne. Bez sekretów ani rzeczywistych danych osobowych.
- Publiczna, mobilna sekcja dokumentacji na stronie bota, z nawigacją i wyszukiwaniem, dostępnymi ścieżkami według odbiorcy. Jedno źródło treści zamiast ręcznie utrzymywanych rozbieżnych kopii.
- Zrzuty rzeczywistego interfejsu po finalizacji UX, na testowych danych; makiety oznaczone jako makiety, nie jako wdrożone funkcje.
- Kryterium ukończenia: instrukcje sprawdzone krok po kroku na docelowej wersji, aktualne linki, zależności i domyślne ustawienia opisane, brak obietnic funkcji niewdrożonych. Dokumentacja sama w sobie nie jest potwierdzeniem produkcyjnego wdrożenia.

Dokument planistyczny, nie instrukcja aktualnego wydania.


## Bramka 1.0 — stabilizacja

Reading Events: #23–#26 scalone, 276 testów na ostatnim CI #565. Bez nowych funkcji do 1.0. Przed dokumentacją: poprawki regresji, automatyczne testy, próby Discord desktop/mobile, konfiguracja ról i przełączników, sprawdzenie wdrożenia i oddzielnego trwałego rejestru usuwania danych. Nie oznaczać wydania jako gotowego bez potwierdzenia tych prób.

## Dokumentacja online

Przewodniki czytelnika, administratora i techniczny oraz checklista są osadzane w aplikacji pod /docs. Referencja ustawień generowana z kodu. Schematy ekranów są ilustracjami, nie rzeczywistymi zrzutami. Realne zrzuty z testowego serwera i weryfikacja procedur nadal wymagane przed 1.0.
