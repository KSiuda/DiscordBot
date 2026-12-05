# 🌴 OazaBot — instrukcja administracji

> Ten przewodnik opisuje obsługę bota z Discorda. Konfiguracja hostingu i panel operatora to osobna dokumentacja.

## 1. Pierwsze uruchomienie

1. Otwórz **/administracja**. Wymaga uprawnienia Zarządzanie serwerem (Manage Server).
2. Otwórz **Role i uprawnienia** lub /uprawnienia.
3. Wybierz moduł, potem tryb dostępu:
   - **Tylko administracja** — domyślnie.
   - **Wszyscy** — każdy członek (z wyjątkiem klubu).
   - **Wybrane role** — wystarczy jedna z maksymalnie 25 wybranych ról.
   - **Wyłączone dla wszystkich** — nie działa nawet dla administracji.
4. W przypadku kumulowanych ról poziomowych wystarczy wskazać najniższą wymaganą rolę. Bot nie nalicza XP. Wybór ról zastępuje poprzednią listę.
5. Klub pozostaje ograniczony do administracji i przypisanych ról klubowych. Zwykli użytkownicy nie widzą niedostępnych przycisków; bezpośrednia komenda również nie daje dostępu.
6. Sprawdź wynik zwykłym kontem; przejrzyj historię zmian w /uprawnienia.

## 2. Funkcje administracyjne

| Funkcja | Ścieżka | Procedura |
|---|---|---|
| Automatyczne wątki | /administracja → Automatyczne wątki | Wybierz kanał, włącz; ustaw nazwę, powitanie i archiwizację |
| Pytanie dnia | /administracja → Pytanie dnia | Dodaj pulę pytań, wybierz kanał i godzinę, sprawdź publikację |
| Przypomnienie grupowe | /administracja → Przypomnienia grupowe | Wybierz kanał, termin i treść |
| Klub książki | /administracja → Zarządzaj klubem | Zbierz propozycje, otwórz rundę, opublikuj kartę, zamknij, wybierz lekturę i utwórz spotkanie |
| Bingo | /bingo | Stwórz planszę z 9 lub 25 kategoriami, wybierz okres, zamknij po zakończeniu |
| Konkursy | /konkursy | Ustaw powiadomienia, kanał i filtr; bot ogłasza nowe otwarte nabory, nie całą istniejącą listę |

### Klub: cykl miesiąca

Zbieranie propozycji → głosowanie → wyniki → lektura. Nowa runda wymaga świadomego rozpoczęcia. Zamknięcie głosowania nie usuwa historii. Ustaw prywatny kanał klubowy w Discordzie, jeżeli wyniki i dyskusja mają być niedostępne dla pozostałych. Widoczność już opublikowanych wiadomości zależy od Discorda, nie od reguł modułu.

## 3. Bezpieczna eksploatacja

- Nie przyznawaj botowi Administrator. Dobieraj uprawnienia kanałowe: widoczność, wysyłanie, historia, tworzenie publicznych wątków i wysyłanie w wątkach. Wydarzenia wymagają właściwych uprawnień do tworzenia wydarzeń.
- Używaj prywatnych kanałów dla treści ograniczonych rolą. Nie traktuj blokady przycisku jako ochrony już wysłanych wiadomości.
- Zgody profili i statystyk są dobrowolne. Nie wymuszaj ich.
- Historia administracyjna pokazuje do 25 ostatnich wpisów, przechowuje maksymalnie 500. Nie jest pełnym, niezmiennym audytem Discorda.
- W razie problemu wyłącz konkretny moduł, sprawdź uprawnienia i zgłoś operatorowi czas, serwer, komendę i objaw.

## 4. Checklista przed udostępnieniem

- [ ] Bot widoczny, /oaza oraz /pomoc działają.
- [ ] Role zwykłych użytkowników, admina i odebranie roli przetestowane.
- [ ] Kanały autowątków, pytania dnia i konkursów wybrane.
- [ ] Klub z osobną rolą i właściwymi kanałami.
- [ ] DM przypomnień i głosowanie działają.
- [ ] Sprawdzone eksport danych, prywatność i zgody.
- [ ] Operator potwierdził readiness, izolację serwerów i kopię zapasową.

Zalecane stopniowe odblokowywanie modułów. Dokumentacja operatora: [panel](operator-dashboard.md), [fundamenty](production-foundations.md), [uprawnienia](feature-access.md).

## Nawigacja

Menu główne prowadzi zawsze do /oaza, Administracja do panelu administracyjnego, Wstecz do panelu nadrzędnego. Zamknij usuwa bieżący prywatny panel. Przypomnienia prywatne są w /przypomnienia, a grupowe w Administracja → Przypomnienia grupowe. Administrator nie może odczytywać ani kasować cudzych prywatnych przypomnień. Po utracie uprawnień administracyjnych nie można zarządzać nawet własnym wcześniejszym przypomnieniem grupowym.
