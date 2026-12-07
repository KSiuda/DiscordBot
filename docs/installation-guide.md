# Instalacja OazaBota na kolejnym serwerze

Zaproszenie istniejącego bota nie wymaga tokena, nowej witryny ani osobnej bazy. Jeśli stawiasz nową instancję, zobacz [pierwsze wdrożenie i hosting](/docs/hosting).

Przed instalacją zapoznaj się z [regulaminem](/terms) i [polityką prywatności](/privacy).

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
