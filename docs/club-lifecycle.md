# Klub książki

Uczestnik: /klub. Administracja: /klub → Zarządzaj klubem lub /administracja → Zarządzaj klubem. Uprawnienie ManageGuild jest sprawdzane przy wykonywaniu operacji.

Etapy: zbieranie propozycji → głosowanie → wyniki → wspólne czytanie. Nowa runda jest jawnie uruchamiana przez administratora; zachowuje aktualną lekturę oraz historię wyników, usuwa bieżące propozycje i głosy. Administrator może usunąć dowolną propozycję tylko w trakcie zbierania. Wyniki pozostają zamrożone po zakończeniu głosowania również przy zerowej frekwencji. Zatwierdzenie lektury jest ręczne (remisy i brak głosów nie wymuszają arbitralnego wyboru).

Dotychczasowe dane: opcjonalny stan Phase jest przechowywany w istniejącym JSON (również PostgreSQL). Starsze rundy odczytują stan z flagi głosowania, zarchiwizowanych propozycji i aktualnej lektury. Przy starych rundach z mieszanymi propozycjami przyjmujemy stan wyników, aby nie nadpisać głosowania. Nie wymaga ręcznej migracji SQL.
