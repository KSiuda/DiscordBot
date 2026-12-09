# Odkrywaj Oazę

Dyskusje, istniejące fora i powiązania książek.

## Wymagania

Dostęp do właściwych modułów; powiązania wymagają Biblioteczki, opcji i widocznych forów.

## Komendy

/spolecznosc, /biblioteczka oraz menu kontekstowe wiadomości.

## Jak korzystać

Jeśli administrator włączy nowy panel, Społeczność (/spolecznosc) otwiera Odkrywaj Oazę. Znajdziesz aktualną lekturę klubu, odnośniki do istniejących kanałów, własną biblioteczkę, profile, statystyki i narzędzia. Nie są zakładane nowe kanały.

- W szczegółach książki mogą pojawić się powiązane posty. W biblioteczce wybierz Odkrywaj dyskusje do moich lektur, aby przeszukać własne planowane, czytane lub wszystkie książki.
- Z menu kontekstowego wiadomości (Aplikacje / Apps) w powiązanym poście wybierz Zobacz książkę w poście; prywatny panel umożliwia dodanie do TBR bez nadpisywania istniejącego wpisu.
- Autor własnego postu na skonfigurowanym forum może, jeśli opcja jest aktywna, użyć Powiąż post z książką. Podaje tytuł, autora i opcjonalnie ISBN. Opublikuj kartę książki wymaga osobnego potwierdzenia; aktualizuje istniejącą kartę bota.
- Bot sprawdza widoczność postów i nie analizuje ich tekstu. Zarchiwizowane lub niewidoczne posty mogą nie pojawić się w wynikach; dyskusje mogą zawierać spoilery.

<!-- preview:discovery -->

## Dla administratora

Przypisz fora, włącz odpowiednie opcje. Administrator może jawnie powiązać post z książką lub usunąć powiązanie w Integracjach. Autor własnego postu może to zrobić sam, jeśli włączono tę funkcję. Dopasowanie różnych ISBN według znormalizowanego tytułu/autora jest opcjonalne i heurystyczne. Karta książki wewnątrz postu jest publikowana tylko na żądanie, po kontroli autora, kanału i uprawnień. Odłączenie nie usuwa starej karty; jej nieaktualny przycisk nie powinien działać.

W razie niejednoznacznego wysłania karty nie próbuj w ciemno tworzyć kolejnej. Integracje → Odzyskaj kartę postu pozwala odzyskać rezerwację przez rzeczywiste ID pasującej wiadomości bota. USUŃ zwalnia rezerwację dopiero po ręcznym sprawdzeniu, że nie wysłano wiadomości. Analogiczne procedury odzyskiwania istnieją dla kart i ogłoszeń klubu.

## Najczęstsze problemy

Brak dyskusji: sprawdź powiązanie książki, widoczność forum i opcję. Bot nie analizuje tekstu wszystkich postów.

Zobacz [pierwsze kroki](/docs/start), [komendy](/docs/commands), [ustawienia](/docs/settings) i [FAQ](/docs/faq).

Wyszukiwanie powiązanych dyskusji: w biblioteczce wybierz **Szukaj powiązanych dyskusji**. Wpisz tytuł, nazwisko autora książki lub ISBN; opcjonalnie ogranicz wyniki do twórcy postu według nazwy lub ID. Nie musisz mieć książki na półce. Wyniki pokazują nazwę postu, jego twórcę (o ile dostępny) i datę utworzenia. Bot sprawdza widoczność, nie zapisuje autora ani treści wiadomości i nie utożsamia twórcy postu ze wszystkimi dyskutującymi. Wymaga opcji Powiązane dyskusje w biblioteczce. Wyniki obejmują wyłącznie jawnie przypisane posty.

### Wiadomości i zwykłe wątki

W szczegółach własnej książki wybierz Powiąż wiadomość i wklej link do swojej wiadomości lub publicznego wątku. Możesz także użyć Powiąż wiadomość lub wątek w biblioteczce i wpisać książkę ręcznie. Obsługiwane są skonfigurowane fora książkowe oraz kanały tekstowe dyskusji klubu, dziennika, Czytanek i Next Read. Prywatne wątki, kanały NSFW i niedostępne kanały są wykluczone. Dla całego postu forum pozostaje dotychczasowe powiązanie i karta. W szczegółach książki przycisk Powiązane wiadomości pokazuje do pięciu sprawdzonych odnośników; wyszukiwarka dyskusji uwzględnia je również bez książki na półce. Odłącz wiadomość lub wątek usuwa własny odnośnik, nie treść Discorda. Eksport i usunięcie kategorii Biblioteczka obejmują nowe powiązania. Nie jest to wyszukiwanie tekstu rozmów.

W menu kontekstowym własnej wiadomości wybierz Aplikacje → Powiąż wiadomość z książką. Wskaż źródło: własna biblioteczka, katalog Google Books/Open Library lub wpis ręczny. Wyszukiwanie i wybór są prywatne, wygasają po pięciu minutach, a zapis nie dodaje książki do biblioteczki. Dotychczasowa komenda Powiąż post z książką nadal dotyczy całego postu na forum.
