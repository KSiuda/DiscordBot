# Akceptacja prywatności i bezpieczeństwa (operator)

Nie wykonuj testów usuwania na danych rzeczywistych czytelników. Nie używaj produkcyjnej bazy jako OAZA_TEST_POSTGRES.

## 1. Stan publiczny i konfiguracja

- Otwórz HTTPS /health/live, /health/ready, /privacy, /terms.
- W /admin sprawdź status rejestru usunięć i kopii; w /admin/privacy dostępne zakresy. Nie udostępniaj konfiguracji sekretów.
- Upewnij się, że poczta discordoazabot@gmail.com przyjmuje wiadomości. Ustal faktyczny region bazy i witryny.
- DPA: sprawdzono publiczną wersję 1.0 w dniu 2026-12-08. Zobacz [rejestr dowodowy](compliance/monsterasp-dpa-2026-12-08.md). Oryginał, ewentualny podpisany PDF i dowody konta przechowuj prywatnie; ich archiwizacja nadal wymaga potwierdzenia.
- Szyfrowanie w spoczynku: operator poinformował 8 grudnia 2026 r. o potwierdzeniu szyfrowania przez MonsterASP. Zachowaj odpowiedź prywatnie i upewnij się, że obejmuje PostgreSQL, pliki, kopie i rejestr usunięć. Jeśli brak, potrzebne jest projektowanie migracji z kluczami i testy na kopii — samo TLS ani hasz hasła operatora nie wystarcza. Nie deklaruj zgodności przed potwierdzeniem.

## 2. Rejestr i kopie

Przed włączeniem Storage__ErasureLedgerVerified=true sprawdź, czy Storage__ErasureLedgerPath wskazuje istniejący prywatny trwały katalog poza katalogiem aplikacji i zachowywany podczas deployu. Ustaw również Storage__ErasureCheckpointPath i Storage__ErasureLedgerId; na nowej instalacji użyj jawnej inicjalizacji zgodnie z docs/erasure-ledger-integrity.md. Zachowaj niezależną zabezpieczoną kopię rejestru i aktualny checkpoint. Wykonaj zapis, restart, replay i odtworzenie w izolowanym środowisku z danymi syntetycznymi. Nie zastępuj uszkodzonego lub brakującego rejestru pustym katalogiem. Nie włączaj funkcji wyłącznie w celu uzyskania znaczka.

## 3. Scenariusz Discord (nowy pusty serwer testowy)

1. Zaproś i autoryzuj bota; nadaj testowym kontom dostęp do Biblioteczki, Przypomnień i Profilów.
2. Dwa konta A/B dodają osobne rozpoznawalne testowe książki, notatki, profile i przypomnienia. Wyłącz dobrowolne udostępnianie.
3. A używa /moje-dane; JSON zawiera tylko dane A z tego serwera. B potwierdza izolację. Usuń pobrane pliki testowe.
4. A używa /prywatnosc → Usuń wybrane dane → Biblioteczka → USUŃ. Książki A znikają, przypomnienia i profil pozostają. Dane B są niezmienione.
5. A usuwa pozostałe dane. Sprawdź nowy eksport, widoczność profilu i brak aktywnych przypomnień A. B zachowuje swoje dane.
6. Zapisz nowe syntetyczne dane A; A opuszcza serwer. Operator /admin/privacy wybiera wyłącznie serwer testowy i dokładne ID A, powtarza ID, potwierdza USUŃ i hasło. Po ponownym dołączeniu A sprawdza eksport. Upewnij się, że dane tego samego konta na innym serwerze pozostają nienaruszone.
7. Sprawdź po restarcie i ponownym deployu, że dane nie wróciły. Nie odtwarzaj kopii nad działającą produkcją. Test restore wykonaj w odizolowanej bazie zgodnie z dokumentacją techniczną.
8. Zapisz datę, wersję, wynik i zanonimizowane informacje; usuń testowe dane i dezaktywuj testowy serwer, jeśli już niepotrzebny.

## 4. CI

PostgresPrivacyLifecycleTests sprawdza osobny magazyn bibliotek, eksport właściciela, selektywne i pełne usuwanie, ponowne otwarcie magazynu, izolację drugiego użytkownika i serwera, ochronę istniejącego zakresu przed restore oraz odtworzenie oczyszczonej starszej kopii. Test nie zastępuje testu Discorda ani weryfikacji infrastruktury.

## 5. Developer Portal

Po publikacji dokumentów ustaw https://oazabot.runasp.net/terms i https://oazabot.runasp.net/privacy. Właściciel zespołu wykonuje weryfikację tożsamości. App Verification jest odrębnym etapem. Nie zaznaczaj oświadczeń bezpieczeństwa bez dowodów. Po incydencie bezpieczeństwa postępuj zgodnie z prawem i wymaganiami powiadamiania Discorda oraz zainteresowanych użytkowników.
