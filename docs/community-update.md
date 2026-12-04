# OazaBot — Community Update

## UX i funkcje

Punkt wejścia: /oaza → Społeczność. Osobne skróty: /spolecznosc, /profil, /buddyread, /bingo, /wyzwania, /konkursy, /statystyki-oazy, /losuj-ksiazke. Wszystkie panele są ephemeral; identyfikatory komponentów zawierają właściciela, a akcje są sprawdzane na właściwym serwerze.

- Profil: opis, niezależne zgody na widoczność profilu, tytułów/autorów/półek oraz udział w statystykach. Wszystkie wyłączone domyślnie. Ukrycie profilu wyłącza udostępnianie półek. Wybór czytelnika przez natywny User Select. Nie udostępniamy ocen, notatek ani dat ukończenia.
- Buddy Read: wybór własnej książki, kanału z uprawnieniami, dołączenie/opuszczenie, ręczne deklarowanie procentowego postępu co 5%, opcjonalne utworzenie publicznego wątku przez organizatora. Widoczność grupy zależy od dostępu do kanału; postępy widzą uczestnicy. Wątek pozostaje wiadomością/zasobem Discorda po zakończeniu grupy; nie obiecujemy ochrony przed spoilerami.
- Bingo: administrator tworzy 9 albo 25 różnych kategorii, wybiera początek oraz długość. Uczestnik wybiera pole i ukończoną w okresie książkę ze swojej biblioteczki. Zakaz duplikatów, liczenie poziomych/pionowych/ukośnych linii, możliwość usunięcia własnego wpisu również po zakończeniu. Dopasowanie tematyczne deklaruje uczestnik. Grafika jest samodzielnym SVG jako prywatny załącznik; nie każdy klient Discord renderuje podgląd SVG. Okładki z dozwolonych źródeł osadzone w pliku, gdy dostępne; w pozostałych polach zastępczy symbol. Brak automatycznej publikacji planszy.
- Wyzwania: liczba ukończonych książek lub ich stron w okresie od dnia stworzenia, indywidualne lub grupowe. Grupowe sumy tylko dla uczestników, zgoda przez dołączenie. Wkład można wycofać także po zamknięciu. Wynik może się zmienić po edycji biblioteczki; zamknięcie ogranicza okres, nie zamraża historycznej sumy. Wspólne sumy cache do 30 sekund.
- Konkursy: odczyt publicznego docs/data.json repo KSiuda/konkursyliterackie; cache 15 min, bez drugiego katalogu. Filtr Proza/Poezja/Inne, pozycje otwarte o znanej dacie końcowej, szczegóły i link do źródła. Prywatne przypomnienia 1/3/7 dni wcześniej o 09:00 czasu polskiego. Przypomnienia nie zmieniają się samoczynnie po zmianie regulaminu. Administrator może włączyć ogłoszenia o nowych otwartych pozycjach na wybranym kanale; istniejące pozycje stanowią bazę. Worker co 15 min, do 8 nowych pozycji w wiadomości, trwałe identyfikatory widzianych wpisów. Możliwy duplikat po awarii pomiędzy wysłaniem a zapisem. Nie monitorujemy zmian regulaminów istniejących pozycji.
- Statystyki: bieżący i poprzedni miesiąc oraz rok, suma ukończonych książek i stron oraz liczba uczestniczących czytelników z ukończonymi książkami. Brak wyników dla mniej niż 5 aktywnych uczestników. Są to sumy opt-in, nie gwarancja pełnej anonimowości. Brak rankingu osobowego.
- TBR: losowanie wyłącznie planowanych książek właściciela, ponowne losowanie bez ostatniej książki, jeśli istnieje alternatywa, rozpoczęcie czytania.

## Architektura

Bazą jest feature/production-foundations (PR #5). W PostgreSQL biblioteczki pozostają w oddzielnych transakcjach per właściciel. Dane społecznościowe mają osobną tabelę oazabot_social_v1; wpisy bingo są w oazabot_bingo_v1 z kluczem (scope,board,owner,cell). Zwykłe operacje nie kopiują stanu społeczności ani nie zapisują tabel społecznościowych. Odczyt planszy wybiera tylko wpisy właściciela ze snapshotu. Zmiany społecznościowe nadal serializują się przez kolejkę zapisów serwera, a część metadanych używa JSON w PostgreSQL. Potrzebne są dodatkowe testy obciążeniowe samych funkcji społecznościowych przy masowym udziale 2500 osób.

Agregaty SQL ograniczone do wskazanych właścicieli i okresu; wspólne wyniki cache 30 s według zbioru zgód i dat, jeden agregat w toku na serwer. Pobieranie okładek: maks. 2 generatory jednocześnie, 4 równoległe pobrania na grafikę, 180 kB na obraz, tylko zatwierdzone hosty i format JPEG/PNG. Nie pobieramy dowolnego URL użytkownika. JSON nadal wspierany dla jednego serwera, ale pełne zapisy pliku pozostają kosztowne.

Backup zawiera dane społeczności i wpisy bingo. Znacznik social-v1 powoduje, że starszy kod PostgreSQL nie otworzy nowego schematu po pierwszym zapisie społecznościowym. Nie wykonywać downgrade bez planu odtworzenia. JSON downgrade również może utracić nowe pola. Nie zmieniano istniejącego środowiska produkcyjnego.

Usunięcie danych społecznościowych usuwa profil, zgody, wpisy bingo, członkostwa i własne grupy/wyzwania. Nie usuwa pozostałych danych prywatnych bota, istniejących wiadomości Discorda ani historycznych kopii zapasowych. Cofnięcie zgody blokuje kolejne odczyty, nie cofa tego, co odbiorca już zobaczył. Pełne usuwanie wszystkich danych użytkownika pozostaje osobnym zadaniem.

## Testy akceptacyjne (Discord)

1. Zwykły członek: /oaza → Społeczność. Sprawdź każdy przycisk, powrót i zamknięcie.
2. Dwa konta: prywatny profil, włącz udostępnianie, odczyt półek, cofnięcie zgody i ponowny odczyt. Prywatna notatka nigdy nie powinna być widoczna.
3. Buddy Read: utwórz z własnej książki, sprawdź nieuprawniony kanał, dołącz drugim kontem, zmień procent, utwórz publiczny wątek, opuść grupę i zakończ.
4. Bingo: utwórz planszę jako administrator, wybierz książkę i pole, sprawdź zły status/datę, powtórzenie, usunięcie, generowanie i otwarcie SVG. Sprawdź brak uprawnień zwykłego członka do tworzenia/zamykania plansz.
5. Wyzwania: indywidualne i grupowe; zakończ książkę, sprawdź przyrost, wycofaj wkład i sprawdź sumę. Nieudostępnione osobiste wyzwanie nie może być dostępne drugiemu kontu.
6. Konkursy: porównaj z katalogiem WWW, wybierz filtr, ustaw przypomnienie, skonfiguruj kanał ogłoszeń i wyłącz. Pierwsze uruchomienie nie publikuje wszystkich pozycji.
7. Statystyki: sprawdź próg pięciu aktywnych uczestników, zgodę i wycofanie zgody, cztery okresy.
8. TBR: pusta półka, jedna i wiele książek, rozpoczęcie lektury i ponowne kliknięcie starej karty.
9. Restart, backup, test dwóch dozwolonych serwerów i izolacja danych. CI nie zastępuje testu klienta Discord ani hostingu.
