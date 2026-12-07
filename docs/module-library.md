# Biblioteczka

Prywatna lista lektur, półki, postęp i cele.

## Wymagania

Dostęp do Biblioteczki.

## Komendy

/biblioteczka, /ksiazki, /szukaj-ksiazki, /import-goodreads, /eksport-biblioteczki.

## Jak korzystać

1. Otwórz /biblioteczka → Dodaj z katalogu lub Dodaj ręcznie.
2. Wyszukaj tytuł, autora albo ISBN. Wybierz wynik i wydanie, jeśli katalog je zwróci. Google Books i Open Library nie mają wszystkich wydań; brak wyniku nie blokuje ręcznego dodania.
3. Wybierz status: planowana (TBR), czytana, przeczytana, porzucona. Nieznana liczba stron może pozostać pusta.
4. Przeglądaj książki, wybierz półkę, wyszukaj i otwórz szczegóły. Zmieniaj status, postęp, strony, datę ukończenia, ocenę 1–10 i notatkę. Przy usuwaniu sprawdź, który wpis zatwierdzasz.
5. Ustaw roczny cel czytelniczy; statystyki pokażą zapisany postęp. Uzupełniaj rzeczywiste daty ukończenia, bo korzystają z nich także bingo i wyzwania.

<!-- preview:library -->

### Import i eksport

- Import Goodreads: pobierz oryginalny CSV, wybierz Import Goodreads, wgraj plik do 4 MB i 5000 wierszy. Sprawdź podgląd, następnie potwierdź. Import dodaje nowe wpisy i pomija duplikaty; nie nadpisuje istniejących.
- Oceny Goodreads 1–5 przeliczane są na skalę 2–10; oryginalna ocena jest zachowywana. Nie importujemy recenzji. Brak daty ukończenia pozostaje nieznany.
- Eksport CSV biblioteczki jest prywatny. To format OazaBota, nie plik przeznaczony do ponownego importu Goodreads. Pełny eksport własnych danych znajdziesz w /prywatnosc.



## Dla administratora

Nadaj dostęp w /administracja → Role i uprawnienia. Do prywatnych półek nie potrzeba dodatkowych kanałów. Wyłączenie blokuje zależne moduły, ale nie usuwa danych.

## Najczęstsze problemy

Brak wyników: dodaj ręcznie. Brak importu: sprawdź format CSV, limit i podgląd. Brak okładki nie blokuje zapisu.

Zobacz [pierwsze kroki](/docs/start), [komendy](/docs/commands), [ustawienia](/docs/settings) i [FAQ](/docs/faq).
